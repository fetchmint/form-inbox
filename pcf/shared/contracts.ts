// Shapes shared with the C# core and the plug-in. Keep in sync with the Custom API contracts.

/** fmint_status option values. */
export const SubmissionStatus = {
    Receiving: 614420000,
    New: 614420001,
    Converting: 614420002,
    Converted: 614420003,
    NeedsAttention: 614420004,
    Spam: 614420005,
    Failed: 614420006,
} as const;

/** Resource key for each status value, e.g. "Status_614420003". */
export function statusKey(status: number | null | undefined): string {
    return Object.values(SubmissionStatus).some((s) => s === status) ? `Status_${status}` : "Status_Unknown";
}

/** fmint_payload. Every field maps to a list of strings. */
export interface Payload {
    schemaVersion: number;
    fields: Record<string, string[]>;
    files?: PayloadFile[];
}

export interface PayloadFile {
    index: number;
    field: string;
    fileName: string;
    contentType: string;
    size: number;
}

/** fmint_trace. */
export interface Trace {
    rules?: TraceRule[];
    steps?: string[];
}

export interface TraceRule {
    ruleId?: string | null;
    name: string;
    matched: boolean;
    conditions?: { text: string; result: boolean }[];
}

/** One item of fmint_createdrecords. */
export interface CreatedRecord {
    table: string;
    /** The table's English display name (or the original label in quotes), written at conversion time. */
    tableLabel?: string;
    id: string;
    label?: string;
    /** "created" or "linked". */
    action?: string;
}

export interface ValidationMessage {
    path: string;
    message: string;
}

/** fmint_TestRule → Result. */
export interface TestRuleResult {
    valid: boolean;
    errors: ValidationMessage[];
    warnings: ValidationMessage[];
    matched?: boolean | null;
    trace?: Trace | null;
    outcome?: string | null;
    status?: number | null;
    records?: PlannedRecord[] | null;
}

export interface PlannedRecord {
    table: string;
    tableLabel: string;
    /** "create" or "link". */
    action: string;
    label?: string | null;
    id?: string | null;
    values?: { column: string; label: string; value: string }[] | null;
}

/** fmint_GetSetupStatus → Result. */
export interface SetupStatus {
    solutionVersion?: string | null;
    relayVersion?: string | null;
    lastSubmissionOn?: string | null;
    receivingOver15Min: number;
    failed: number;
    applicationUsers: ApplicationUser[];
    allowedTables: AllowedTable[];
    checks?: { id: string; ok: boolean; text: string }[];
}

export interface ApplicationUser {
    id: string;
    name: string;
    hasServiceRole: boolean;
    hasAllowedTablesRole: boolean;
}

export interface AllowedTable {
    table: string;
    label: string;
    create: boolean;
    read: boolean;
    write: boolean;
    append: boolean;
    appendTo: boolean;
    assign?: boolean;
}

/** Table metadata the rule designer needs, already reduced to what it shows. */
export interface TableMetadata {
    logicalName: string;
    displayName: string;
    primaryIdAttribute: string;
    primaryNameAttribute: string;
    columns: ColumnMetadata[];
}

export interface ColumnMetadata {
    logicalName: string;
    displayName: string;
    /** AttributeType, e.g. String, Memo, Integer, Decimal, DateTime, Boolean, Picklist, Lookup, Customer. */
    type: string;
    required: boolean;
    /** Choice and Yes/No options. */
    options?: { value: number; label: string }[];
    /** Lookup targets (logical names). */
    targets?: string[];
}

export interface WebFormInfo {
    id: string;
    name: string;
    knownFields: string[];
}

export interface SubmissionSummary {
    id: string;
    name: string;
    receivedOn: string | null;
    status: number | null;
    senderEmail?: string | null;
}

export interface OwnerOption {
    type: "team" | "user";
    id: string;
    name: string;
}

export interface AttachmentInfo {
    id: string;
    fileName: string;
    size: number | null;
    mimeType: string | null;
}
