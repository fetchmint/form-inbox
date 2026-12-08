using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using FormInbox.Core.Metadata;

namespace FormInbox.Core.Conversion
{
    /// <summary>Result of converting submitted text to a column value.</summary>
    public sealed class Converted
    {
        private Converted(bool isEmpty, object? value, string? error) { IsEmpty = isEmpty; Value = value; Error = error; }

        /// <summary>Nothing was submitted; the column is left out.</summary>
        public bool IsEmpty { get; }
        public object? Value { get; }
        /// <summary>Plain-language reason when the text doesn't fit the column.</summary>
        public string? Error { get; }
        public bool Ok => Error == null;

        public static Converted Empty() => new Converted(true, null, null);
        public static Converted Of(object value) => new Converted(false, value, null);
        public static Converted Fail(string error) => new Converted(false, null, error);
    }

    /// <summary>
    /// Turns submitted text into typed column values. Dates: ISO <c>yyyy-mm-dd</c> first (HTML date inputs),
    /// then the form's locale. Numbers: plain <c>12.5</c> first (HTML number inputs), then the locale.
    /// </summary>
    public static class ValueConverter
    {
        public const string DefaultLocale = "nl-BE";

        /// <summary>Pseudo-locale for fixed values typed into a rule: only <c>12.5</c> and <c>2026-03-14</c> are accepted.</summary>
        public const string Constant = "constant";

        private static readonly HashSet<string> TrueWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "on", "yes", "ja", "oui", "1", "true", "y", "j" };
        private static readonly HashSet<string> FalseWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "off", "no", "nee", "non", "0", "false", "n" };

        private static readonly string[] IsoFormats =
        {
            "yyyy-MM-dd", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.FFFFFFF",
            "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss",
        };

        private static readonly Regex PlainNumber = new Regex(@"^[+-]?\d+(\.\d+)?$", RegexOptions.CultureInvariant);

        public static Converted Convert(ColumnInfo column, IReadOnlyList<string> values, string? locale, IDictionary<string, int>? choices = null, bool invert = false)
        {
            var present = values.Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).ToList();

            if (column.Type == ColumnType.Boolean)
            {
                return ToBoolean(column, present, invert);
            }

            if (present.Count == 0) return Converted.Empty();

            if (column.Type == ColumnType.String || column.Type == ColumnType.Memo)
            {
                // Repeated field names (checkboxes) are joined as text.
                var text = string.Join(", ", present);
                if (column.MaxLength.HasValue && text.Length > column.MaxLength.Value)
                {
                    return Converted.Fail($"Column {column.Label} allows {column.MaxLength.Value} characters, got {text.Length}.");
                }
                return Converted.Of(text);
            }

            if (present.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            {
                return Converted.Fail($"Column {column.Label} expects one value, got {present.Count}: {Quote(string.Join(", ", present))}.");
            }

            var value = present[0];
            switch (column.Type)
            {
                case ColumnType.Integer:
                case ColumnType.BigInt:
                    return ToWholeNumber(column, value, locale);
                case ColumnType.Decimal:
                case ColumnType.Double:
                case ColumnType.Money:
                    return ToNumber(column, value, locale);
                case ColumnType.DateTime:
                    return ToDate(column, value, locale);
                case ColumnType.Choice:
                    return ToChoice(column, value, choices);
                case ColumnType.Lookup:
                case ColumnType.Customer:
                case ColumnType.Owner:
                    return Converted.Fail($"Column {column.Label} is a lookup; link it to the contact or account instead of a form field.");
                default:
                    return Converted.Fail($"Form Inbox can't fill column {column.Label} (type not supported).");
            }
        }

        private static Converted ToBoolean(ColumnInfo column, List<string> present, bool invert)
        {
            bool result;
            if (present.Count == 0)
            {
                // An unticked checkbox isn't sent at all.
                result = false;
            }
            else if (present.All(TrueWords.Contains))
            {
                result = true;
            }
            else if (present.All(FalseWords.Contains))
            {
                result = false;
            }
            else
            {
                return Converted.Fail($"Column {column.Label} expects yes or no, got {Quote(present[0])}.");
            }
            return Converted.Of(invert ? !result : result);
        }

        private static Converted ToWholeNumber(ColumnInfo column, string value, string? locale)
        {
            var parsed = ParseNumber(value, locale);
            if (parsed == null || parsed.Value != decimal.Truncate(parsed.Value))
            {
                return Converted.Fail($"Column {column.Label} expects a whole number, got {Quote(value)}.");
            }
            var range = CheckRange(column, parsed.Value, value);
            if (range != null) return range;
            if (column.Type == ColumnType.BigInt) return Converted.Of((long)parsed.Value);
            if (parsed.Value < int.MinValue || parsed.Value > int.MaxValue)
            {
                return Converted.Fail($"Column {column.Label} can't hold {Quote(value)}.");
            }
            return Converted.Of((int)parsed.Value);
        }

        private static Converted ToNumber(ColumnInfo column, string value, string? locale)
        {
            var parsed = ParseNumber(value, locale);
            if (parsed == null)
            {
                return Converted.Fail($"Column {column.Label} expects a number, got {Quote(value)}.");
            }
            var range = CheckRange(column, parsed.Value, value);
            if (range != null) return range;
            var number = column.Precision.HasValue ? Math.Round(parsed.Value, column.Precision.Value, MidpointRounding.AwayFromZero) : parsed.Value;
            switch (column.Type)
            {
                case ColumnType.Money: return Converted.Of(new MoneyValue(number));
                case ColumnType.Double: return Converted.Of((double)number);
                default: return Converted.Of(number);
            }
        }

        private static Converted? CheckRange(ColumnInfo column, decimal number, string value)
        {
            if ((column.MinValue.HasValue && number < column.MinValue.Value) || (column.MaxValue.HasValue && number > column.MaxValue.Value))
            {
                return Converted.Fail($"Column {column.Label} accepts {Format(column.MinValue)} to {Format(column.MaxValue)}, got {Quote(value)}.");
            }
            return null;
        }

        private static Converted ToDate(ColumnInfo column, string value, string? locale)
        {
            var parsed = ParseDate(value, locale);
            if (parsed == null)
            {
                return Converted.Fail($"Column {column.Label} expects a date, got {Quote(value)}.");
            }
            var date = column.DateOnly ? DateTime.SpecifyKind(parsed.Value.Date, DateTimeKind.Unspecified) : parsed.Value;
            return Converted.Of(date);
        }

        private static Converted ToChoice(ColumnInfo column, string value, IDictionary<string, int>? choices)
        {
            // With a value map, only mapped values are accepted: a visitor can't pick an option the map leaves out.
            if (choices != null && choices.Count > 0)
            {
                foreach (var pair in choices)
                {
                    if (string.Equals(pair.Key.Trim(), value, StringComparison.OrdinalIgnoreCase))
                    {
                        return column.Options.Any(o => o.Value == pair.Value)
                            ? Converted.Of(new ChoiceValue(pair.Value))
                            : Converted.Fail($"Column {column.Label} has no choice with value {pair.Value}.");
                    }
                }
                return Converted.Fail($"Column {column.Label} has no mapped choice for {Quote(value)}. Mapped values: {string.Join(", ", choices.Keys)}.");
            }

            var byLabel = column.Options.FirstOrDefault(o => string.Equals(o.Label.Trim(), value, StringComparison.OrdinalIgnoreCase));
            if (byLabel != null) return Converted.Of(new ChoiceValue(byLabel.Value));

            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && column.Options.Any(o => o.Value == number))
            {
                return Converted.Of(new ChoiceValue(number));
            }

            var labels = string.Join(", ", column.Options.Select(o => o.Label));
            return Converted.Fail($"Column {column.Label} has no choice for {Quote(value)}. Choices: {labels}.");
        }

        /// <summary>
        /// Parses a number. Comma-decimal locales (nl-BE): <c>12,50</c>, <c>1.234,50</c> and <c>1.500</c> (thousands);
        /// point-decimal locales: <c>1,234.50</c>. Otherwise a plain <c>12.5</c> as HTML number inputs send it.
        /// Anything else (<c>1.2.3</c>, <c>1,5,0</c>) is refused rather than guessed.
        /// </summary>
        public static decimal? ParseNumber(string text, string? locale)
        {
            var value = Regex.Replace(text.Trim(), @"[\s\u00A0\u202F€$£]", "");
            if (value.Length == 0) return null;

            if (locale != Constant)
            {
                var comma = DecimalSeparator(locale) == ",";
                var grouped = comma ? GroupedComma : GroupedPoint;
                var localDecimal = comma ? CommaDecimal : null;
                if (grouped.IsMatch(value))
                {
                    value = comma ? value.Replace(".", "").Replace(",", ".") : value.Replace(",", "");
                }
                else if (localDecimal != null && localDecimal.IsMatch(value))
                {
                    value = value.Replace(",", ".");
                }
            }

            if (!PlainNumber.IsMatch(value)) return null;
            return decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                ? number
                : (decimal?)null;
        }

        private static readonly Regex GroupedComma = new Regex(@"^[+-]?\d{1,3}(\.\d{3})+(,\d+)?$", RegexOptions.CultureInvariant);
        private static readonly Regex GroupedPoint = new Regex(@"^[+-]?\d{1,3}(,\d{3})+(\.\d+)?$", RegexOptions.CultureInvariant);
        private static readonly Regex CommaDecimal = new Regex(@"^[+-]?\d+,\d+$", RegexOptions.CultureInvariant);

        /// <summary>Parses ISO dates first, then <c>dd/mm/yyyy</c> (or <c>mm/dd/yyyy</c> for month-first locales).</summary>
        public static DateTime? ParseDate(string text, string? locale)
        {
            var value = text.Trim();
            if (DateTime.TryParseExact(value, IsoFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso)) return iso;
            if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var offset) && value.Length > 10 && value[4] == '-')
            {
                return offset.UtcDateTime;
            }

            if (locale == Constant) return null;
            var dayFirst = !IsMonthFirst(locale);
            var formats = new List<string>();
            foreach (var separator in new[] { "/", "-", "." })
            {
                var date = dayFirst ? $"d{separator}M{separator}yyyy" : $"M{separator}d{separator}yyyy";
                formats.Add(date);
                formats.Add(date + " H:mm");
                formats.Add(date + " H:mm:ss");
            }
            return DateTime.TryParseExact(value, formats.ToArray(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
                ? local
                : (DateTime?)null;
        }

        private static string DecimalSeparator(string? locale)
        {
            var culture = Culture(locale);
            return culture.NumberFormat.NumberDecimalSeparator == "," ? "," : ".";
        }

        private static bool IsMonthFirst(string? locale) =>
            Culture(locale).DateTimeFormat.ShortDatePattern.TrimStart().StartsWith("M", StringComparison.OrdinalIgnoreCase);

        private static CultureInfo Culture(string? locale)
        {
            try
            {
                return CultureInfo.GetCultureInfo(string.IsNullOrWhiteSpace(locale) ? DefaultLocale : locale!.Trim());
            }
            catch (CultureNotFoundException)
            {
                return CultureInfo.GetCultureInfo(DefaultLocale);
            }
        }

        private static string Quote(string value) => "'" + (value.Length > 60 ? value.Substring(0, 57) + "..." : value) + "'";

        private static string Format(decimal? value) => value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "any";
    }
}
