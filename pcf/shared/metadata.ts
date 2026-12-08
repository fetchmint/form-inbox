import { ColumnMetadata, TableMetadata } from "./contracts";

// Raw Web API metadata shapes (only the properties we select).
export interface RawLabel {
    UserLocalizedLabel?: { Label?: string | null } | null;
}

export interface RawAttribute {
    LogicalName: string;
    DisplayName?: RawLabel | null;
    AttributeType: string;
    RequiredLevel?: { Value?: string | null } | null;
    IsValidForCreate?: boolean | null;
    IsCustomAttribute?: boolean | null;
    AttributeOf?: string | null;
}

export interface RawEntityDefinition {
    LogicalName: string;
    DisplayName?: RawLabel | null;
    PrimaryIdAttribute: string;
    PrimaryNameAttribute: string;
    Attributes: RawAttribute[];
}

/** System and audit columns a rule may never write. */
const HIDDEN_COLUMNS = new Set([
    "createdon",
    "createdby",
    "createdonbehalfby",
    "modifiedon",
    "modifiedby",
    "modifiedonbehalfby",
    "overriddencreatedon",
    "ownerid",
    "owningbusinessunit",
    "owningteam",
    "owninguser",
    "statecode",
    "statuscode",
    "importsequencenumber",
    "versionnumber",
    "timezoneruleversionnumber",
    "utcconversiontimezonecode",
]);

/** Attribute types that can't be filled from a submitted text value. */
const HIDDEN_TYPES = new Set([
    "Virtual",
    "EntityName",
    "Owner",
    "State",
    "Status",
    "Uniqueidentifier",
    "PartyList",
    "CalendarRules",
    "ManagedProperty",
]);

export function label(raw: RawLabel | null | undefined, fallback: string): string {
    return raw?.UserLocalizedLabel?.Label ?? fallback;
}

export function isMappable(attribute: RawAttribute, primaryIdAttribute: string): boolean {
    return (
        attribute.IsValidForCreate === true &&
        !attribute.AttributeOf &&
        attribute.LogicalName !== primaryIdAttribute &&
        !HIDDEN_COLUMNS.has(attribute.LogicalName) &&
        !HIDDEN_TYPES.has(attribute.AttributeType)
    );
}

/** Reduces raw metadata to the mappable columns, sorted by display name. */
export function reduceTableMetadata(
    raw: RawEntityDefinition,
    options: Record<string, { value: number; label: string }[]>,
    targets: Record<string, string[]>,
): TableMetadata {
    const columns: ColumnMetadata[] = raw.Attributes.filter((a) => isMappable(a, raw.PrimaryIdAttribute))
        .map((a) => ({
            logicalName: a.LogicalName,
            displayName: label(a.DisplayName, a.LogicalName),
            type: a.AttributeType,
            required: a.RequiredLevel?.Value === "SystemRequired" || a.RequiredLevel?.Value === "ApplicationRequired",
            options: options[a.LogicalName],
            targets: targets[a.LogicalName],
        }))
        .sort((x, y) => x.displayName.localeCompare(y.displayName));
    return {
        logicalName: raw.LogicalName,
        displayName: label(raw.DisplayName, raw.LogicalName),
        primaryIdAttribute: raw.PrimaryIdAttribute,
        primaryNameAttribute: raw.PrimaryNameAttribute,
        columns,
    };
}

export function isLookup(column: ColumnMetadata | undefined): boolean {
    return column?.type === "Lookup" || column?.type === "Customer";
}
