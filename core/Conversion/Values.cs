using System;

namespace FormInbox.Core.Conversion
{
    /// <summary>A choice option value (the plug-in turns it into OptionSetValue).</summary>
    public sealed class ChoiceValue
    {
        public ChoiceValue(int value) { Value = value; }
        public int Value { get; }
        public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>A currency amount (the plug-in turns it into Money).</summary>
    public sealed class MoneyValue
    {
        public MoneyValue(decimal value) { Value = value; }
        public decimal Value { get; }
        public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>A lookup to an existing row (the plug-in turns it into EntityReference).</summary>
    public sealed class LookupValue
    {
        public LookupValue(string table, Guid id) { Table = table; Id = id; }
        public string Table { get; }
        public Guid Id { get; }
        public override string ToString() => Table + ":" + Id;
    }

    /// <summary>A lookup to a record of the same plan that is only created during execution.</summary>
    public sealed class PlannedLookup
    {
        public PlannedLookup(string step) { Step = step; }
        /// <summary><c>contact</c> or <c>account</c>.</summary>
        public string Step { get; }
        public override string ToString() => "(new " + Step + ")";
    }
}
