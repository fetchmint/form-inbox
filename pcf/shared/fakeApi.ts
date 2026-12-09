// Fake Dataverse used in the local test harness (`npm start`), so every control can be tried
// without an environment. The data tells the kayak-rental story from the samples.
import {
    AttachmentInfo,
    ColumnMetadata,
    CreatedRecord,
    OwnerOption,
    Payload,
    PlannedRecord,
    SetupStatus,
    SubmissionStatus,
    SubmissionSummary,
    TableMetadata,
    TestRuleResult,
    Trace,
    ValidationMessage,
    WebFormInfo,
} from "./contracts";
import type { DataverseApi, TestRuleRequest } from "./dataverse";
import { RawAttribute, RawEntityDefinition, isLookup, reduceTableMetadata } from "./metadata";
import { Condition, Mapping, RuleDefinition, mappingSource, parseDefinition } from "./rule";

export const FAKE_WEB_FORM_ID = "3b5d2f9e-6a41-4c1e-9d7a-2f0b8c4e1a01";
const ALLOWED_TABLES_ROLE = "Form Inbox – allowed tables";

const delay = (ms = 250) => new Promise<void>((resolve) => setTimeout(resolve, ms));

function attr(LogicalName: string, label: string, AttributeType: string, required = false, extra: Partial<RawAttribute> = {}): RawAttribute {
    return {
        LogicalName,
        DisplayName: { UserLocalizedLabel: { Label: label } },
        AttributeType,
        RequiredLevel: { Value: required ? "ApplicationRequired" : "None" },
        IsValidForCreate: true,
        ...extra,
    };
}

/** Columns every table has; the designer must hide them. */
const SYSTEM_ATTRIBUTES = [
    attr("createdon", "Created On", "DateTime", false, { IsValidForCreate: false }),
    attr("createdby", "Created By", "Lookup", false, { IsValidForCreate: false }),
    attr("modifiedon", "Modified On", "DateTime", false, { IsValidForCreate: false }),
    attr("overriddencreatedon", "Record Created On", "DateTime"),
    attr("ownerid", "Owner", "Owner", true),
    attr("statecode", "Status", "State", true),
    attr("statuscode", "Status Reason", "Status"),
    attr("importsequencenumber", "Import Sequence Number", "Integer"),
];

function table(LogicalName: string, label: string, PrimaryNameAttribute: string, attributes: RawAttribute[]): RawEntityDefinition {
    const PrimaryIdAttribute = `${LogicalName}id`;
    return {
        LogicalName,
        DisplayName: { UserLocalizedLabel: { Label: label } },
        PrimaryIdAttribute,
        PrimaryNameAttribute,
        Attributes: [attr(PrimaryIdAttribute, label, "Uniqueidentifier"), ...attributes, ...SYSTEM_ATTRIBUTES],
    };
}

const TABLES: Record<string, { raw: RawEntityDefinition; options: Record<string, { value: number; label: string }[]>; targets: Record<string, string[]> }> = {
    contact: {
        raw: table("contact", "Contact", "fullname", [
            attr("firstname", "First Name", "String"),
            attr("lastname", "Last Name", "String", true),
            attr("fullname", "Full Name", "String", false, { IsValidForCreate: false }),
            attr("emailaddress1", "Email", "String"),
            attr("mobilephone", "Mobile Phone", "String"),
            attr("telephone1", "Business Phone", "String"),
            attr("parentcustomerid", "Company Name", "Customer"),
            attr("donotbulkemail", "Do not allow Bulk Emails", "Boolean"),
            attr("preferredcontactmethodcode", "Preferred Method of Contact", "Picklist"),
            attr("description", "Description", "Memo"),
        ]),
        options: {
            donotbulkemail: [
                { value: 1, label: "Do Not Allow" },
                { value: 0, label: "Allow" },
            ],
            preferredcontactmethodcode: [
                { value: 1, label: "Any" },
                { value: 2, label: "Email" },
                { value: 3, label: "Phone" },
            ],
        },
        targets: { parentcustomerid: ["account", "contact"] },
    },
    account: {
        raw: table("account", "Account", "name", [
            attr("name", "Account Name", "String", true),
            attr("telephone1", "Main Phone", "String"),
            attr("emailaddress1", "Email", "String"),
            attr("websiteurl", "Website", "String"),
            attr("primarycontactid", "Primary Contact", "Lookup"),
        ]),
        options: {},
        targets: { primarycontactid: ["contact"] },
    },
    incident: {
        raw: table("incident", "Case", "title", [
            attr("title", "Case Title", "String", true),
            attr("customerid", "Customer", "Customer", true),
            attr("primarycontactid", "Contact", "Lookup"),
            attr("caseorigincode", "Origin", "Picklist"),
            attr("prioritycode", "Priority", "Picklist"),
            attr("description", "Description", "Memo"),
        ]),
        options: {
            caseorigincode: [
                { value: 1, label: "Phone" },
                { value: 2, label: "Email" },
                { value: 3, label: "Web" },
            ],
            prioritycode: [
                { value: 1, label: "High" },
                { value: 2, label: "Normal" },
                { value: 3, label: "Low" },
            ],
        },
        targets: { customerid: ["account", "contact"], primarycontactid: ["contact"] },
    },
    kyk_kayakrental: {
        raw: table("kyk_kayakrental", "Kayak rental", "kyk_name", [
            attr("kyk_name", "Booking", "String", true),
            attr("kyk_startdate", "Start date", "DateTime", true),
            attr("kyk_kayaktype", "Kayak type", "Picklist", true),
            attr("kyk_customer", "Customer", "Lookup", true),
            attr("kyk_people", "Number of people", "Integer"),
            attr("kyk_channel", "Channel", "String"),
            attr("kyk_newsletter", "Newsletter", "Boolean"),
            attr("kyk_notes", "Notes", "Memo"),
        ]),
        options: {
            kyk_kayaktype: [
                { value: 614420000, label: "Single kayak" },
                { value: 614420001, label: "Double kayak" },
                { value: 614420002, label: "Canoe" },
            ],
            kyk_newsletter: [
                { value: 1, label: "Yes" },
                { value: 0, label: "No" },
            ],
        },
        targets: { kyk_customer: ["contact"] },
    },
};

const KNOWN_FIELDS = ["email", "first_name", "last_name", "phone", "company", "date", "kayak", "people", "newsletter", "extras", "message", "website", "booking"];

interface FakeSubmission extends SubmissionSummary {
    source: "direct" | "api";
    payload: Payload;
}

function fields(values: Record<string, string | string[]>): Record<string, string[]> {
    const result: Record<string, string[]> = {};
    for (const [key, value] of Object.entries(values)) result[key] = Array.isArray(value) ? value : [value];
    return result;
}

const SUBMISSIONS: FakeSubmission[] = [
    {
        id: "8c0e3a52-1f7b-4d36-a1c9-5e2b7d9f0a11",
        name: "Kayak booking 2026-12-08 13:42 UTC",
        receivedOn: "2026-12-08T13:42:00Z",
        status: SubmissionStatus.NeedsAttention,
        source: "direct",
        payload: {
            schemaVersion: 1,
            fields: fields({
                email: "jan.peeters@example.be",
                first_name: "Jan",
                last_name: "Peeters",
                phone: "+32 470 12 34 56",
                company: "Peeters Outdoor BV",
                date: "14/03/2026",
                kayak: "double",
                people: "2",
                newsletter: "on",
                extras: ["paddle leash", "dry bag"],
                message: "We'd like an early start, around 9 am. Details: https://www.example.be/tours/lys",
                website: "",
            }),
            files: [{ index: 0, field: "booking", fileName: "booking-confirmation.pdf", contentType: "application/pdf", size: 182345 }],
        },
    },
    {
        id: "8c0e3a52-1f7b-4d36-a1c9-5e2b7d9f0a12",
        name: "Kayak booking 2026-12-07 09:15 UTC",
        receivedOn: "2026-12-07T09:15:00Z",
        status: SubmissionStatus.Converted,
        source: "direct",
        payload: {
            schemaVersion: 1,
            fields: fields({ email: "sofie.maes@example.com", first_name: "Sofie", last_name: "Maes", date: "2026-04-02", kayak: "single", people: "1", website: "" }),
            files: [],
        },
    },
    {
        id: "8c0e3a52-1f7b-4d36-a1c9-5e2b7d9f0a13",
        name: "Kayak booking 2026-12-06 18:03 UTC",
        receivedOn: "2026-12-06T18:03:00Z",
        status: SubmissionStatus.Spam,
        source: "direct",
        payload: { schemaVersion: 1, fields: fields({ email: "win@prize.example", first_name: "Winner", website: "http://cheap.example" }), files: [] },
    },
    {
        id: "8c0e3a52-1f7b-4d36-a1c9-5e2b7d9f0a14",
        name: "Kayak booking 2026-12-05 11:27 UTC",
        receivedOn: "2026-12-05T11:27:00Z",
        status: SubmissionStatus.Failed,
        source: "api",
        payload: {
            schemaVersion: 1,
            fields: fields({ email: "lucas.dubois@example.fr", first_name: "Lucas", last_name: "Dubois", date: "31/02/2026", kayak: "triple", people: "3" }),
            files: [],
        },
    },
];

const EXISTING_CONTACTS: Record<string, { id: string; name: string; account?: string }> = {
    "jan.peeters@example.be": { id: "5a1f0c3e-2b4d-4e6f-8a9b-0c1d2e3f4a51", name: "Jan Peeters", account: "Peeters Outdoor BV" },
};

/** A sample for the Submission viewer in the harness when its bound columns are empty. */
export const FAKE_SUBMISSION = {
    id: SUBMISSIONS[0].id,
    status: SubmissionStatus.Converted as number,
    payload: JSON.stringify(SUBMISSIONS[0].payload),
    trace: JSON.stringify({
        rules: [
            { ruleId: "c7d2a1b0-0000-4000-8000-000000000001", name: "Spam trap", matched: false, conditions: [{ text: "website is not empty", result: false }] },
            {
                ruleId: "c7d2a1b0-0000-4000-8000-000000000002",
                name: "Bookings",
                matched: true,
                conditions: [
                    { text: "email is not empty", result: true },
                    { text: "kayak is one of single, double", result: true },
                ],
            },
        ],
        steps: [
            "Contact: found Jan Peeters by email.",
            "Account: used the contact's parent account Peeters Outdoor BV.",
            "Kayak rental: created Jan Peeters – 14/03/2026.",
            "Attachments: copied 1 file to the Kayak rental.",
            "Owner: assigned to team Bookings.",
        ],
    } satisfies Trace),
    outcome: "Linked contact Jan Peeters, linked account Peeters Outdoor BV, created Kayak rental Jan Peeters – 14/03/2026, copied 1 attachment and assigned it to team Bookings.",
    createdRecords: JSON.stringify([
        { table: "contact", id: "5a1f0c3e-2b4d-4e6f-8a9b-0c1d2e3f4a51", label: "Jan Peeters", action: "linked" },
        { table: "account", id: "5a1f0c3e-2b4d-4e6f-8a9b-0c1d2e3f4a52", label: "Peeters Outdoor BV", action: "linked" },
        { table: "kyk_kayakrental", id: "5a1f0c3e-2b4d-4e6f-8a9b-0c1d2e3f4a53", label: "Jan Peeters – 14/03/2026", action: "created" },
    ] satisfies CreatedRecord[]),
};

const SETUP_STATUS: SetupStatus = {
    solutionVersion: "0.1.0.0",
    relayVersion: "0.1.0",
    lastSubmissionOn: "2026-12-08T13:42:00Z",
    receivingOver15Min: 0,
    failed: 1,
    applicationUsers: [{ id: "0f9e8d7c-6b5a-4938-8271-605f4e3d2c1b", name: "form-inbox-relay", hasServiceRole: true, hasAllowedTablesRole: true }],
    allowedTables: [
        { table: "contact", label: "Contact", create: true, read: true, write: true, append: true, appendTo: true, assign: true },
        { table: "account", label: "Account", create: true, read: true, write: true, append: true, appendTo: true, assign: true },
        { table: "incident", label: "Case", create: true, read: true, write: true, append: true, appendTo: false, assign: true },
        { table: "kyk_kayakrental", label: "Kayak rental", create: true, read: true, write: true, append: true, appendTo: true, assign: true },
    ],
    checks: [
        { id: "appUser", ok: true, text: "Application user exists with both roles" },
        { id: "plugin", ok: true, text: "The conversion plug-in step is enabled" },
    ],
};

export class FakeDataverseApi implements DataverseApi {
    public readonly isFake = true;

    public async getSetupStatus(): Promise<SetupStatus> {
        await delay();
        return SETUP_STATUS;
    }

    public async getTableMetadata(name: string): Promise<TableMetadata> {
        await delay(100);
        const t = TABLES[name];
        if (!t) throw new Error(`Table ${name} not found.`);
        return reduceTableMetadata(t.raw, t.options, t.targets);
    }

    public async getWebForm(id: string): Promise<WebFormInfo> {
        await delay(100);
        return { id, name: "Kayak booking", knownFields: KNOWN_FIELDS };
    }

    public async listSubmissions(): Promise<SubmissionSummary[]> {
        await delay();
        return SUBMISSIONS.map(({ id, name, receivedOn, status, payload }) => ({ id, name, receivedOn, status, senderEmail: payload.fields.email?.[0] ?? null }));
    }

    public async searchOwners(type: "team" | "user", text: string): Promise<OwnerOption[]> {
        await delay(150);
        const names = type === "team" ? ["Bookings", "Customer service", "Sales"] : ["Anna De Smet", "Lotte Claes", "Pieter Janssens"];
        return names
            .filter((n) => n.toLowerCase().includes(text.trim().toLowerCase()))
            .map((n, i) => ({ type, id: `9d8c7b6a-0000-4000-8000-00000000000${type === "team" ? i : i + 5}`, name: n }));
    }

    public async listAttachments(): Promise<AttachmentInfo[]> {
        await delay();
        return [{ id: "7e6d5c4b-0000-4000-8000-000000000001", fileName: "booking-confirmation.pdf", size: 182345, mimeType: "application/pdf" }];
    }

    public async testRule(request: TestRuleRequest): Promise<TestRuleResult> {
        await delay(400);
        const parsed = parseDefinition(request.definition);
        if (!parsed.ok) return { valid: false, errors: [{ path: "", message: `The rule isn't valid JSON: ${parsed.error}` }], warnings: [] };
        const definition = parsed.definition;
        const result: TestRuleResult = { valid: true, errors: [], warnings: [] };
        validate(definition, result);
        const submission = SUBMISSIONS.find((s) => s.id === request.submissionId);
        if (submission) simulate(definition, submission, result);
        result.valid = result.errors.length === 0;
        return result;
    }
}

function columnsOf(name: string | undefined): ColumnMetadata[] {
    const t = name ? TABLES[name] : undefined;
    return t ? reduceTableMetadata(t.raw, t.options, t.targets).columns : [];
}

function tableLabel(name: string): string {
    return SETUP_STATUS.allowedTables.find((t) => t.table === name)?.label ?? name;
}

function validate(definition: RuleDefinition, result: TestRuleResult): void {
    const error = (path: string, message: string) => result.errors.push({ path, message });
    const warn = (path: string, message: string) => result.warnings.push({ path, message });
    if (definition.when.length === 0 && !definition.spam) {
        warn("when", "This rule has no conditions, so it matches every submission. Rules after it will never run.");
    }
    definition.when.forEach((c, i) => {
        if (c.type === "field" && !c.field) error(`when[${i}]`, "Choose the form field this condition checks.");
        else if (c.type === "field" && !KNOWN_FIELDS.includes(c.field)) warn(`when[${i}]`, `No submission has sent a field called "${c.field}" yet.`);
    });
    if (definition.spam) return;
    if (definition.contact && !definition.contact.emailField) error("contact.emailField", "Choose the form field that holds the email address.");
    if (definition.contact) checkMappings("contact", definition.contact.mappings, "contact", result);
    if (definition.account && !definition.account.useContactParent && !definition.account.nameField) {
        error("account", "Choose the form field with the company name, or use the contact's parent account.");
    }
    const main = definition.main;
    if (main) {
        if (!main.table) error("main.table", "Choose the table to create.");
        else if (!SETUP_STATUS.allowedTables.some((t) => t.table === main.table && t.create)) {
            error("main.table", `Form Inbox isn't allowed to create ${tableLabel(main.table)} yet. Ask your admin to add it to the role ${ALLOWED_TABLES_ROLE}.`);
        } else {
            checkMappings("main", main.mappings, main.table, result);
            for (const column of columnsOf(main.table).filter((c) => c.required)) {
                if (!main.mappings.some((m) => m.column === column.logicalName)) {
                    error("main", `${column.displayName} is required for a ${tableLabel(main.table)}. Add a mapping for it.`);
                }
            }
            if (main.mappings.some((m) => m.lookup === "account") && !definition.account) {
                error("main", "A column is linked to the account, but the Account step is off.");
            }
            if (main.table === "incident" && definition.attachments) {
                warn("attachments", "Form Inbox can't append notes to Cases yet: the role is missing Append To on Case.");
            }
        }
    }
    if (definition.owner && !definition.owner.id) error("owner", "Choose a team or user, or switch the Owner step off.");
}

function checkMappings(step: string, mappings: Mapping[], tableName: string, result: TestRuleResult): void {
    const columns = columnsOf(tableName);
    mappings.forEach((m, i) => {
        const path = `${step}.mappings[${i}]`;
        const column = columns.find((c) => c.logicalName === m.column);
        if (!column) {
            result.errors.push({ path, message: m.column ? `Column ${m.column} doesn't exist or can't be set.` : "Choose a column." });
            return;
        }
        const source = mappingSource(m);
        if (isLookup(column) && (source === "field" || source === "constant")) {
            result.errors.push({ path, message: `${column.displayName} is a lookup: link it to the contact or the account.` });
        } else if (source === "field" && !m.field) {
            result.errors.push({ path, message: `Choose the form field for ${column.displayName}.` });
        } else if (source === "field" && m.field && !KNOWN_FIELDS.includes(m.field)) {
            result.warnings.push({ path, message: `No submission has sent a field called "${m.field}" yet.` });
        }
        if (column.type === "Picklist" && source === "field") {
            const values = Object.values(m.choices ?? {});
            if (values.length === 0) result.warnings.push({ path, message: `Map the submitted values to ${column.displayName} choices; other values will fail.` });
            if (values.some((v) => !column.options?.some((o) => o.value === v))) {
                result.errors.push({ path, message: `A mapped value isn't a ${column.displayName} choice.` });
            }
        }
    });
}

function firstValue(submission: FakeSubmission, field: string | undefined): string {
    return (field ? submission.payload.fields[field]?.join(", ") : undefined) ?? "";
}

function evaluate(c: Condition, s: FakeSubmission, emailField: string): { text: string; result: boolean } {
    if (c.type === "source") return { text: `source is ${c.value}`, result: s.source === c.value };
    if (c.type === "contact") {
        const exists = !!EXISTING_CONTACTS[firstValue(s, emailField).trim().toLowerCase()];
        return c.op === "exists" ? { text: "a contact with this email exists", result: exists } : { text: "no contact with this email exists", result: !exists };
    }
    const value = firstValue(s, c.field);
    const empty = value.trim() === "";
    switch (c.op) {
        case "empty":
            return { text: `${c.field} is empty`, result: empty };
        case "notEmpty":
            return { text: `${c.field} is not empty`, result: !empty };
        case "equals":
            return { text: `${c.field} equals "${c.value ?? ""}"`, result: value.trim().toLowerCase() === (c.value ?? "").trim().toLowerCase() };
        case "contains":
            return { text: `${c.field} contains "${c.value ?? ""}"`, result: value.toLowerCase().includes((c.value ?? "").toLowerCase()) };
        default:
            return {
                text: `${c.field} is one of ${(c.values ?? []).join(", ")}`,
                result: (c.values ?? []).some((v) => v.trim().toLowerCase() === value.trim().toLowerCase()),
            };
    }
}

function simulate(definition: RuleDefinition, s: FakeSubmission, result: TestRuleResult): void {
    const emailField = definition.contact?.emailField ?? "email";
    const spamTrap = evaluate({ type: "field", field: "website", op: "notEmpty" }, s, emailField);
    const conditions = definition.when.map((c) => evaluate(c, s, emailField));
    const matched = !spamTrap.result && conditions.every((c) => c.result);
    const steps: string[] = [];
    result.trace = {
        rules: [
            { ruleId: "c7d2a1b0-0000-4000-8000-000000000001", name: "Spam trap (order 1)", matched: spamTrap.result, conditions: [spamTrap] },
            ...(spamTrap.result ? [] : [{ ruleId: null, name: "This rule (draft)", matched, conditions }]),
        ],
        steps,
    };
    result.records = [];
    if (spamTrap.result) {
        result.matched = false;
        result.status = SubmissionStatus.Spam;
        result.outcome = 'The earlier rule "Spam trap" matches first, so this submission would be marked as spam. This rule isn\'t reached.';
        return;
    }
    result.matched = matched;
    if (!matched) {
        result.status = SubmissionStatus.NeedsAttention;
        result.outcome = "This rule doesn't match. No other rule matches either, so the submission would wait in Needs attention.";
        return;
    }
    if (definition.spam) {
        result.status = SubmissionStatus.Spam;
        result.outcome = "Would mark this submission as spam and stop.";
        return;
    }
    if (definition.finish !== "convert") {
        result.status = SubmissionStatus.NeedsAttention;
        result.outcome = "Would create nothing and send the submission to Needs attention with this rule pre-selected.";
        return;
    }

    const records: PlannedRecord[] = [];
    const errors: ValidationMessage[] = [];
    const sentence: string[] = [];
    let contactLabel = "";
    let accountLabel = "";
    const existing = EXISTING_CONTACTS[firstValue(s, emailField).trim().toLowerCase()];
    if (definition.contact) {
        if (existing) {
            contactLabel = existing.name;
            records.push({ table: "contact", tableLabel: "Contact", action: "link", label: existing.name, id: existing.id, values: [] });
            steps.push(`Contact: found ${existing.name} by email.`);
            sentence.push(`link contact ${existing.name}`);
        } else {
            const values = [{ column: "emailaddress1", label: "Email", value: firstValue(s, emailField) }, ...convert(definition.contact.mappings, "contact", s, "", "", errors, "contact")];
            contactLabel = [firstValue(s, "first_name"), firstValue(s, "last_name")].filter(Boolean).join(" ") || firstValue(s, emailField);
            records.push({ table: "contact", tableLabel: "Contact", action: "create", label: contactLabel, id: null, values });
            steps.push("Contact: no contact with this email, would create one.");
            sentence.push(`create contact ${contactLabel}`);
        }
    }
    if (definition.account) {
        const company = firstValue(s, definition.account.nameField);
        if (definition.account.useContactParent && existing?.account) {
            accountLabel = existing.account;
            records.push({ table: "account", tableLabel: "Account", action: "link", label: accountLabel, id: "5a1f0c3e-2b4d-4e6f-8a9b-0c1d2e3f4a52", values: [] });
            steps.push(`Account: used the contact's parent account ${accountLabel}.`);
            sentence.push(`link account ${accountLabel}`);
        } else if (company && definition.account.create) {
            accountLabel = company;
            records.push({ table: "account", tableLabel: "Account", action: "create", label: company, id: null, values: [{ column: "name", label: "Account Name", value: company }] });
            steps.push(`Account: no account named ${company}, would create one.`);
            sentence.push(`create account ${company}`);
        } else {
            steps.push("Account: skipped.");
        }
    }
    const main = definition.main;
    if (main?.table) {
        const values = convert(main.mappings, main.table, s, contactLabel, accountLabel, errors, "main");
        const t = TABLES[main.table];
        const label = values.find((v) => v.column === t?.raw.PrimaryNameAttribute)?.value ?? "(no name)";
        records.push({ table: main.table, tableLabel: tableLabel(main.table), action: "create", label, id: null, values });
        steps.push(`${tableLabel(main.table)}: would create ${label}.`);
        sentence.push(`create ${tableLabel(main.table)} ${label}`);
    }
    const files = s.payload.files?.length ?? 0;
    if (definition.attachments && files > 0) sentence.push(`copy ${files} attachment${files === 1 ? "" : "s"}`);
    if (definition.owner?.id) sentence.push(`assign to ${definition.owner.type} ${definition.owner.name}`);

    result.records = records;
    if (errors.length > 0) {
        result.errors.push(...errors);
        result.status = SubmissionStatus.Failed;
        result.outcome = `Would fail: ${errors[0].message}`;
        return;
    }
    result.status = SubmissionStatus.Converted;
    result.outcome = sentence.length ? `Would ${sentence.join(", ")}.` : "Would convert without creating records.";
}

const DMY = /^(\d{1,2})\/(\d{1,2})\/(\d{4})$/;
const TRUE_WORDS = ["on", "yes", "ja", "oui", "1", "true"];

function convert(
    mappings: Mapping[],
    tableName: string,
    s: FakeSubmission,
    contactLabel: string,
    accountLabel: string,
    errors: ValidationMessage[],
    step: string,
): { column: string; label: string; value: string }[] {
    const columns = columnsOf(tableName);
    return mappings.flatMap((m, i) => {
        const column = columns.find((c) => c.logicalName === m.column);
        if (!column) return [];
        const fail = (message: string) => errors.push({ path: `${step}.mappings[${i}]`, message });
        const source = mappingSource(m);
        let value = source === "constant" ? (m.constant ?? "") : source === "field" ? firstValue(s, m.field) : source === "contact" ? contactLabel : accountLabel;
        if (source === "contact" || source === "account") value = value ? `${value} (${source})` : "";
        else if (column.type === "DateTime" && value) {
            const dmy = DMY.exec(value);
            const iso = dmy ? `${dmy[3]}-${dmy[2].padStart(2, "0")}-${dmy[1].padStart(2, "0")}` : value;
            const date = new Date(`${iso}T00:00:00Z`);
            if (!/^\d{4}-\d{2}-\d{2}$/.test(iso) || isNaN(date.getTime()) || date.toISOString().slice(0, 10) !== iso) {
                fail(`${column.displayName} expects a date, got '${value}'.`);
            } else value = iso;
        } else if (column.type === "Picklist" && value) {
            const optionValue = source === "constant" ? Number(value) : m.choices?.[value.trim().toLowerCase()] ?? m.choices?.[value];
            const option = column.options?.find((o) => o.value === optionValue);
            if (option) value = option.label;
            else fail(`'${value}' isn't mapped to a ${column.displayName} choice.`);
        } else if (column.type === "Boolean") {
            value = TRUE_WORDS.includes(value.trim().toLowerCase()) !== (m.invert === true) ? "Yes" : "No";
        }
        return [{ column: column.logicalName, label: column.displayName, value }];
    });
}
