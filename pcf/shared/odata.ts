const GUID = /^\{?([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\}?$/;
const LOGICAL_NAME = /^[a-z_][a-z0-9_]*$/;

/** Lower-case GUID without braces, or null when the value isn't a GUID. */
export function normalizeGuid(value: string | null | undefined): string | null {
    const match = GUID.exec((value ?? "").trim());
    return match ? match[1].toLowerCase() : null;
}

/** Table and column logical names are checked against this pattern before they go into a URL. */
export function isLogicalName(value: string | null | undefined): boolean {
    return !!value && LOGICAL_NAME.test(value);
}

/** Escapes a value for use inside an OData string literal ('...') in a query string. */
export function odataString(value: string): string {
    return `'${encodeURIComponent(value.replace(/'/g, "''"))}'`;
}

/** Reads a typed value from a loosely typed Web API row. */
export function readString(row: Record<string, unknown>, key: string): string | null {
    const value = row[key];
    return typeof value === "string" ? value : null;
}

export function readNumber(row: Record<string, unknown>, key: string): number | null {
    const value = row[key];
    return typeof value === "number" ? value : null;
}
