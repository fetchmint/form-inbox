// Rule definition JSON (fmint_definition), schemaVersion 1.
// Every object keeps unknown properties so a newer definition survives an edit in this designer.

export type FieldOp = "empty" | "notEmpty" | "equals" | "contains" | "isOneOf";

export type Condition =
    | { type: "field"; field: string; op: FieldOp; value?: string; values?: string[]; [extra: string]: unknown }
    | { type: "source"; value: "direct" | "api"; [extra: string]: unknown }
    | { type: "contact"; op: "exists" | "notExists"; [extra: string]: unknown };

export interface Mapping {
    column: string;
    field?: string;
    constant?: string;
    lookup?: "contact" | "account";
    choices?: Record<string, number>;
    /** Yes/No columns: store the opposite (a ticked "newsletter" box → donotbulkemail = No). */
    invert?: boolean;
    [extra: string]: unknown;
}

export type MappingSource = "field" | "constant" | "contact" | "account";

export interface ContactStep {
    emailField: string;
    alsoMatch: "none" | "phone" | "lastName";
    phoneField?: string;
    mappings: Mapping[];
    [extra: string]: unknown;
}

export interface AccountStep {
    useContactParent: boolean;
    nameField?: string;
    create: boolean;
    [extra: string]: unknown;
}

export interface MainStep {
    table: string;
    mappings: Mapping[];
    [extra: string]: unknown;
}

export interface OwnerStep {
    type: "team" | "user";
    id: string;
    name: string;
    [extra: string]: unknown;
}

export interface RuleDefinition {
    schemaVersion: 1;
    when: Condition[];
    spam?: boolean | null;
    contact?: ContactStep | null;
    account?: AccountStep | null;
    main?: MainStep | null;
    attachments?: boolean | null;
    owner?: OwnerStep | null;
    finish?: "convert" | "review" | null;
    [extra: string]: unknown;
}

export type ParseResult = { ok: true; definition: RuleDefinition } | { ok: false; error: string };

/** A new rule: no conditions, match the contact on "email", send to review. */
export function defaultDefinition(): RuleDefinition {
    return {
        schemaVersion: 1,
        when: [],
        spam: false,
        contact: defaultContact(),
        account: null,
        main: null,
        attachments: false,
        owner: null,
        finish: "review",
    };
}

export function defaultContact(): ContactStep {
    return { emailField: "email", alsoMatch: "none", mappings: [] };
}

export function defaultAccount(): AccountStep {
    return { useContactParent: true, nameField: "", create: false };
}

/** Empty text → the default definition. Unparsable or non-object JSON → an error; the caller must not overwrite it. */
export function parseDefinition(text: string | null | undefined): ParseResult {
    if (!text?.trim()) return { ok: true, definition: defaultDefinition() };
    let parsed: unknown;
    try {
        parsed = JSON.parse(text);
    } catch (e) {
        return { ok: false, error: e instanceof Error ? e.message : String(e) };
    }
    if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) return { ok: false, error: "The definition is not a JSON object." };
    const raw = parsed as Partial<RuleDefinition>;
    if (raw.schemaVersion !== undefined && raw.schemaVersion !== 1) {
        return { ok: false, error: `Unsupported schemaVersion ${String(raw.schemaVersion)}.` };
    }
    return {
        ok: true,
        definition: {
            ...raw,
            schemaVersion: 1,
            when: Array.isArray(raw.when) ? raw.when : [],
            contact: raw.contact ? { ...raw.contact, mappings: Array.isArray(raw.contact.mappings) ? raw.contact.mappings : [] } : raw.contact,
            main: raw.main ? { ...raw.main, mappings: Array.isArray(raw.main.mappings) ? raw.main.mappings : [] } : raw.main,
        },
    };
}

export function serializeDefinition(definition: RuleDefinition): string {
    return JSON.stringify({ ...definition, schemaVersion: 1 }, null, 2);
}

export function mappingSource(mapping: Mapping): MappingSource {
    if (mapping.lookup === "contact" || mapping.lookup === "account") return mapping.lookup;
    if (mapping.constant !== undefined) return "constant";
    return "field";
}

/** Switches a mapping to another source, keeping exactly one of field / constant / lookup. */
export function withSource(mapping: Mapping, source: MappingSource): Mapping {
    const { field: _field, constant: _constant, lookup: _lookup, choices, invert, ...rest } = mapping;
    switch (source) {
        case "field":
            return { ...rest, field: "", ...(choices ? { choices } : {}), ...(invert ? { invert } : {}) };
        case "constant":
            return { ...rest, constant: "" };
        default:
            return { ...rest, lookup: source };
    }
}
