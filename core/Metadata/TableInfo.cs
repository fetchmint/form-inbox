using System;
using System.Collections.Generic;
using System.Linq;

namespace FormInbox.Core.Metadata
{
    public enum Ownership { None, User, Organization, BusinessUnit, Other }

    public enum ColumnType { String, Memo, Integer, BigInt, Decimal, Double, Money, DateTime, Boolean, Choice, Lookup, Customer, Owner, Other }

    public enum RequiredLevel { None, Recommended, ApplicationRequired, SystemRequired }

    /// <summary>The part of table metadata the engine needs. Filled by the plug-in from Dataverse.</summary>
    public sealed class TableInfo
    {
        public string LogicalName { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string DisplayCollectionName { get; set; } = "";
        public string PrimaryIdAttribute { get; set; } = "";
        public string PrimaryNameAttribute { get; set; } = "";
        public Ownership Ownership { get; set; }
        public bool IsCustomizable { get; set; } = true;
        public bool IsIntersect { get; set; }
        public List<ColumnInfo> Columns { get; set; } = new List<ColumnInfo>();

        /// <summary>
        /// False when Dataverse has no English label for the table: the labels above are then the original ones, quoted,
        /// and sentences say "a record in \"Aanvraag\"" instead of lower-casing a foreign word.
        /// </summary>
        public bool EnglishLabels { get; set; } = true;

        public ColumnInfo? Column(string logicalName) =>
            Columns.FirstOrDefault(c => string.Equals(c.LogicalName, logicalName, StringComparison.OrdinalIgnoreCase));

        public string Plural => string.IsNullOrEmpty(DisplayCollectionName) ? DisplayName : DisplayCollectionName;
    }

    public sealed class ColumnInfo
    {
        public string LogicalName { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public ColumnType Type { get; set; }
        public bool DateOnly { get; set; }
        public RequiredLevel RequiredLevel { get; set; }
        public bool IsValidForCreate { get; set; } = true;
        public int? MaxLength { get; set; }
        public decimal? MinValue { get; set; }
        public decimal? MaxValue { get; set; }
        public int? Precision { get; set; }
        public List<ChoiceOption> Options { get; set; } = new List<ChoiceOption>();
        public List<string> Targets { get; set; } = new List<string>();

        public string Label => string.IsNullOrEmpty(DisplayName) ? LogicalName : DisplayName;
    }

    public sealed class ChoiceOption
    {
        public ChoiceOption() { }
        public ChoiceOption(int value, string label) { Value = value; Label = label; }
        public int Value { get; set; }
        public string Label { get; set; } = "";
    }

    /// <summary>What the role "Form Inbox – allowed tables" grants on one table.</summary>
    public sealed class TablePrivileges
    {
        public bool Create { get; set; }
        public bool Read { get; set; }
        public bool Write { get; set; }
        public bool Append { get; set; }
        public bool AppendTo { get; set; }
        public bool Assign { get; set; }

        public static TablePrivileges All() => new TablePrivileges { Create = true, Read = true, Write = true, Append = true, AppendTo = true, Assign = true };
    }

    /// <summary>Columns that are never mapped from a submission (system, audit and ownership columns).</summary>
    public static class SystemColumns
    {
        private static readonly HashSet<string> Hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "createdon", "createdby", "createdonbehalfby", "modifiedon", "modifiedby", "modifiedonbehalfby",
            "overriddencreatedon", "ownerid", "owninguser", "owningteam", "owningbusinessunit", "statecode", "statuscode",
            "importsequencenumber", "versionnumber", "timezoneruleversionnumber", "utcconversiontimezonecode",
            "processid", "stageid", "traversedpath", "transactioncurrencyid", "exchangerate",
        };

        public static bool IsHidden(TableInfo table, string column) =>
            Hidden.Contains(column) || string.Equals(column, table.PrimaryIdAttribute, StringComparison.OrdinalIgnoreCase);
    }
}
