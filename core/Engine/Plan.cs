using System;
using System.Collections.Generic;
using System.Linq;

namespace FormInbox.Core.Engine
{
    /// <summary>What a conversion will do. Built by <see cref="Planner"/> (read-only), run by <see cref="PlanExecutor"/>.</summary>
    public sealed class Plan
    {
        public PlannedRecord? Account { get; set; }
        public PlannedRecord? Contact { get; set; }
        public PlannedRecord? Main { get; set; }

        /// <summary><c>main</c>, <c>contact</c> or null: where attachments are copied after conversion.</summary>
        public string? AttachmentTarget { get; set; }

        public IEnumerable<PlannedRecord> Records => new[] { Account, Contact, Main }.Where(r => r != null).Select(r => r!);
    }

    public sealed class PlannedRecord
    {
        /// <summary><c>account</c>, <c>contact</c> or <c>main</c>.</summary>
        public string Step { get; set; } = "";
        public string Table { get; set; } = "";
        public string TableLabel { get; set; } = "";
        /// <summary>See <see cref="Metadata.TableInfo.EnglishLabels"/>.</summary>
        public bool TableLabelIsEnglish { get; set; } = true;
        public string Label { get; set; } = "";

        /// <summary>Set when an existing record is linked instead of created.</summary>
        public Guid? ExistingId { get; set; }

        /// <summary>Column values for a new record, in mapping order.</summary>
        public List<PlannedValue> Values { get; } = new List<PlannedValue>();

        public bool IsNew => !ExistingId.HasValue;
    }

    public sealed class PlannedValue
    {
        public PlannedValue(string column, string label, object? value, string display)
        {
            Column = column; Label = label; Value = value; Display = display;
        }
        public string Column { get; }
        public string Label { get; }
        public object? Value { get; }
        public string Display { get; }
    }
}
