import {
    AttachmentInfo,
    OwnerOption,
    SetupStatus,
    SubmissionSummary,
    TableMetadata,
    TestRuleResult,
    WebFormInfo,
} from "./contracts";
import { FakeDataverseApi } from "./fakeApi";
import { RawEntityDefinition, RawLabel, label, reduceTableMetadata } from "./metadata";
import { isLogicalName, normalizeGuid, odataString, readNumber, readString } from "./odata";

/** Every Dataverse call the controls make goes through this interface. */
export interface DataverseApi {
    /** True when this is the fake used in the local test harness. */
    readonly isFake: boolean;
    getSetupStatus(): Promise<SetupStatus>;
    testRule(request: TestRuleRequest): Promise<TestRuleResult>;
    getTableMetadata(table: string): Promise<TableMetadata>;
    getWebForm(id: string): Promise<WebFormInfo>;
    listSubmissions(webFormId: string): Promise<SubmissionSummary[]>;
    searchOwners(type: "team" | "user", text: string): Promise<OwnerOption[]>;
    listAttachments(submissionId: string): Promise<AttachmentInfo[]>;
}

export interface TestRuleRequest {
    /** Draft rule definition JSON. */
    definition: string;
    /** The rule being edited, so the check "an earlier rule hides this one" doesn't compare it with its own saved copy. */
    ruleId?: string | null;
    webFormId?: string | null;
    /** Without a submission only validation runs. */
    submissionId?: string | null;
}

/**
 * `context.page` exists at run time in model-driven apps but isn't in the PCF typings.
 * It carries the org URL and, on a form, the current record.
 */
interface PageInfo {
    getClientUrl?: () => string;
    entityId?: string;
    entityTypeName?: string;
}

function getPage(context: ComponentFramework.Context<unknown>): PageInfo | undefined {
    return (context as unknown as { page?: PageInfo }).page;
}

/** The org URL from `context.page.getClientUrl()`, or null when it's missing or throws. */
export function getClientUrl(context: ComponentFramework.Context<unknown>): string | null {
    try {
        const url = getPage(context)?.getClientUrl?.();
        return typeof url === "string" && url.startsWith("http") ? url.replace(/\/+$/, "") : null;
    } catch {
        return null;
    }
}

/** The local test harness fills every text property with "val"; the controls treat that as empty. */
export function isHarnessPlaceholder(api: DataverseApi, value: string | null | undefined): boolean {
    return api.isFake && value === "val";
}

/** Id of the record the control sits on, or null on a new record. */
export function getRecordId(context: ComponentFramework.Context<unknown>): string | null {
    return normalizeGuid(getPage(context)?.entityId);
}

/**
 * Real data when the org URL is known. Fake data only in the local test harness (`npm start`):
 * there `context.page.getClientUrl` throws and the page is served from localhost.
 * Anywhere else without an org URL we fall back to the page's own origin (same-origin calls).
 */
/**
 * True in the canvas page designer (Power Apps Studio): there is no org URL and the page isn't served from the
 * org's own domain, so Custom APIs can't be called. Controls show a neutral preview message instead.
 */
export function isDesigner(context: ComponentFramework.Context<unknown>): boolean {
    return getClientUrl(context) === null && /(^|\.)powerapps\.com$/i.test(window.location.hostname);
}

export function createDataverseApi(context: ComponentFramework.Context<unknown>): DataverseApi {
    const clientUrl = getClientUrl(context);
    if (clientUrl) return new WebDataverseApi(context.webAPI, clientUrl);
    if (["localhost", "127.0.0.1"].includes(window.location.hostname)) return new FakeDataverseApi();
    return new WebDataverseApi(context.webAPI, window.location.origin);
}

type Row = Record<string, unknown>;

interface OptionRow {
    Value: number;
    Label?: RawLabel | null;
}

/**
 * Real implementation.
 *
 * Table rows go through `context.webAPI`. Custom APIs and metadata don't: `context.webAPI`
 * has no Execute for Custom APIs, so the controls call the Web API with a same-origin
 * `fetch` to `<org>/api/data/v9.2/...`. The browser sends the user's session cookie, so every
 * call runs with the signed-in user's own permissions.
 */
class WebDataverseApi implements DataverseApi {
    public readonly isFake = false;
    private readonly metadataCache = new Map<string, Promise<TableMetadata>>();

    constructor(
        private readonly webAPI: ComponentFramework.WebApi,
        private readonly clientUrl: string,
    ) {}

    public async getSetupStatus(): Promise<SetupStatus> {
        const response = await this.request<{ Result?: string }>("GET", "fmint_GetSetupStatus()");
        const result = JSON.parse(response.Result ?? "{}") as Partial<SetupStatus>;
        return {
            ...result,
            receivingOver15Min: result.receivingOver15Min ?? 0,
            failed: result.failed ?? 0,
            applicationUsers: result.applicationUsers ?? [],
            allowedTables: result.allowedTables ?? [],
        };
    }

    public async testRule(request: TestRuleRequest): Promise<TestRuleResult> {
        const body: Record<string, string> = { Definition: request.definition };
        const webFormId = normalizeGuid(request.webFormId);
        const submissionId = normalizeGuid(request.submissionId);
        const ruleId = normalizeGuid(request.ruleId);
        if (webFormId) body.WebFormId = webFormId;
        if (submissionId) body.SubmissionId = submissionId;
        if (ruleId) body.RuleId = ruleId;
        const response = await this.request<{ Result?: string }>("POST", "fmint_TestRule", body);
        const result = JSON.parse(response.Result ?? "{}") as Partial<TestRuleResult>;
        return { ...result, valid: result.valid ?? false, errors: result.errors ?? [], warnings: result.warnings ?? [] };
    }

    public getTableMetadata(table: string): Promise<TableMetadata> {
        let cached = this.metadataCache.get(table);
        if (!cached) {
            cached = this.loadTableMetadata(table);
            cached.catch(() => this.metadataCache.delete(table));
            this.metadataCache.set(table, cached);
        }
        return cached;
    }

    private async loadTableMetadata(table: string): Promise<TableMetadata> {
        if (!isLogicalName(table)) throw new Error(`Invalid table name: ${table}`);
        const base = `EntityDefinitions(LogicalName='${table}')`;
        const [entity, picklists, booleans, lookups] = await Promise.all([
            this.request<RawEntityDefinition>(
                "GET",
                `${base}?$select=LogicalName,DisplayName,PrimaryIdAttribute,PrimaryNameAttribute` +
                    "&$expand=Attributes($select=LogicalName,DisplayName,AttributeType,RequiredLevel,IsValidForCreate,IsCustomAttribute,AttributeOf)",
            ),
            this.request<{ value: { LogicalName: string; OptionSet?: { Options?: OptionRow[] } | null; GlobalOptionSet?: { Options?: OptionRow[] } | null }[] }>(
                "GET",
                `${base}/Attributes/Microsoft.Dynamics.CRM.PicklistAttributeMetadata?$select=LogicalName&$expand=OptionSet($select=Options),GlobalOptionSet($select=Options)`,
            ),
            this.request<{ value: { LogicalName: string; OptionSet?: { TrueOption?: OptionRow; FalseOption?: OptionRow } | null }[] }>(
                "GET",
                `${base}/Attributes/Microsoft.Dynamics.CRM.BooleanAttributeMetadata?$select=LogicalName&$expand=OptionSet($select=TrueOption,FalseOption)`,
            ),
            this.request<{ value: { LogicalName: string; Targets?: string[] | null }[] }>(
                "GET",
                `${base}/Attributes/Microsoft.Dynamics.CRM.LookupAttributeMetadata?$select=LogicalName,Targets`,
            ),
        ]);
        const toOption = (o: OptionRow) => ({ value: o.Value, label: label(o.Label, String(o.Value)) });
        const options: Record<string, { value: number; label: string }[]> = {};
        for (const p of picklists.value) {
            options[p.LogicalName] = (p.OptionSet?.Options ?? p.GlobalOptionSet?.Options ?? []).map(toOption);
        }
        for (const b of booleans.value) {
            const set = b.OptionSet;
            options[b.LogicalName] = [set?.TrueOption, set?.FalseOption].filter((o): o is OptionRow => !!o).map(toOption);
        }
        const targets: Record<string, string[]> = {};
        for (const l of lookups.value) targets[l.LogicalName] = l.Targets ?? [];
        return reduceTableMetadata(entity, options, targets);
    }

    public async getWebForm(id: string): Promise<WebFormInfo> {
        const guid = requireGuid(id);
        const row = (await this.webAPI.retrieveRecord("fmint_webform", guid, "?$select=fmint_name,fmint_knownfields")) as Row;
        return { id: guid, name: readString(row, "fmint_name") ?? "", knownFields: splitLines(readString(row, "fmint_knownfields")) };
    }

    public async listSubmissions(webFormId: string): Promise<SubmissionSummary[]> {
        const guid = requireGuid(webFormId);
        const result = await this.webAPI.retrieveMultipleRecords(
            "fmint_submission",
            `?$select=fmint_name,fmint_receivedon,fmint_status,fmint_senderemail&$filter=_fmint_webformid_value eq ${guid}&$orderby=fmint_receivedon desc&$top=25`,
        );
        return result.entities.map((e: Row) => ({
            id: readString(e, "fmint_submissionid") ?? "",
            name: readString(e, "fmint_name") ?? "",
            receivedOn: readString(e, "fmint_receivedon"),
            status: readNumber(e, "fmint_status"),
            senderEmail: readString(e, "fmint_senderemail"),
        }));
    }

    public async searchOwners(type: "team" | "user", text: string): Promise<OwnerOption[]> {
        const search = odataString(text.trim());
        if (type === "team") {
            // Only owner teams (teamtype 0) can own records.
            const result = await this.webAPI.retrieveMultipleRecords(
                "team",
                `?$select=teamid,name&$filter=teamtype eq 0 and contains(name,${search})&$orderby=name&$top=10`,
            );
            return result.entities.map((e: Row) => ({ type, id: readString(e, "teamid") ?? "", name: readString(e, "name") ?? "" }));
        }
        const result = await this.webAPI.retrieveMultipleRecords(
            "systemuser",
            `?$select=systemuserid,fullname&$filter=isdisabled eq false and contains(fullname,${search})&$orderby=fullname&$top=10`,
        );
        return result.entities.map((e: Row) => ({ type, id: readString(e, "systemuserid") ?? "", name: readString(e, "fullname") ?? "" }));
    }

    public async listAttachments(submissionId: string): Promise<AttachmentInfo[]> {
        const guid = requireGuid(submissionId);
        const result = await this.webAPI.retrieveMultipleRecords(
            "annotation",
            `?$select=filename,filesize,mimetype&$filter=_objectid_value eq ${guid}`,
        );
        return result.entities
            .map((e: Row) => ({
                id: readString(e, "annotationid") ?? "",
                fileName: readString(e, "filename") ?? "",
                size: readNumber(e, "filesize"),
                mimeType: readString(e, "mimetype"),
            }))
            .filter((a) => a.fileName);
    }

    private async request<T>(method: "GET" | "POST", path: string, body?: unknown): Promise<T> {
        const response = await fetch(`${this.clientUrl}/api/data/v9.2/${path}`, {
            method,
            credentials: "same-origin",
            headers: {
                Accept: "application/json",
                "OData-MaxVersion": "4.0",
                "OData-Version": "4.0",
                "Content-Type": "application/json; charset=utf-8",
            },
            body: body === undefined ? undefined : JSON.stringify(body),
        });
        const text = await response.text();
        let json: T & { error?: { message?: string } };
        try {
            json = (text ? JSON.parse(text) : {}) as T & { error?: { message?: string } };
        } catch {
            throw new Error(`${response.status} ${response.statusText}`);
        }
        if (!response.ok) throw new Error(json.error?.message ?? `${response.status} ${response.statusText}`);
        return json;
    }
}

function requireGuid(value: string): string {
    const guid = normalizeGuid(value);
    if (!guid) throw new Error(`Not a GUID: ${value}`);
    return guid;
}

export function splitLines(value: string | null | undefined): string[] {
    return (value ?? "")
        .split(/\r?\n/)
        .map((s) => s.trim())
        .filter((s) => s.length > 0);
}
