using System.Text.RegularExpressions;

namespace FormInbox.Relay.Dataverse;

public static partial class OData
{
    [GeneratedRegex("^[a-z_][a-z0-9_]{0,99}$")]
    private static partial Regex NamePattern();

    /// <summary>A table, entity set or column name, checked against an allow-list pattern before it goes into a URL.</summary>
    public static string Name(string name) =>
        NamePattern().IsMatch(name) ? name : throw new ArgumentException("Not a valid metadata name.", nameof(name));

    /// <summary>A string literal for a <c>$filter</c>, with single quotes doubled.</summary>
    public static string Literal(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}
