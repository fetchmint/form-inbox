using FormInbox.Core.Conversion;
using FormInbox.Core.Metadata;

namespace FormInbox.Core.Tests;

public class ValueConverterTests
{
    private static readonly ColumnInfo DateOnly = new() { LogicalName = "d", DisplayName = "Start date", Type = ColumnType.DateTime, DateOnly = true };
    private static readonly ColumnInfo Amount = new() { LogicalName = "a", DisplayName = "Price", Type = ColumnType.Money, Precision = 2 };
    private static readonly ColumnInfo Kayak = new()
    {
        LogicalName = "k", DisplayName = "Kayak type", Type = ColumnType.Choice,
        Options = { new(100000000, "Single kayak"), new(100000001, "Double kayak") },
    };

    [Theory]
    [InlineData("2026-03-14", "nl-BE")]
    [InlineData("14/03/2026", "nl-BE")]
    [InlineData("14-03-2026", "fr-BE")]
    [InlineData("14.3.2026", "nl-BE")]
    [InlineData("2026-03-14", "en-US")]
    [InlineData("03/14/2026", "en-US")]
    public void Reads_iso_dates_first_then_the_locale(string text, string locale)
    {
        var result = ValueConverter.Convert(DateOnly, [text], locale);
        Assert.True(result.Ok, result.Error);
        Assert.Equal(new DateTime(2026, 3, 14), result.Value);
    }

    [Fact]
    public void Rejects_an_impossible_date_in_plain_language()
    {
        var result = ValueConverter.Convert(DateOnly, ["31/02/2026"], "nl-BE");
        Assert.False(result.Ok);
        Assert.Equal("Column Start date expects a date, got '31/02/2026'.", result.Error);
    }

    [Fact]
    public void Rejects_text_that_is_no_date()
    {
        Assert.Equal("Column Start date expects a date, got 'next Friday'.", ValueConverter.Convert(DateOnly, ["next Friday"], "nl-BE").Error);
    }

    [Theory]
    [InlineData("12,50", "nl-BE", "12.50")]
    [InlineData("12.50", "nl-BE", "12.50")]      // HTML number input
    [InlineData("1.234,50", "nl-BE", "1234.50")]
    [InlineData("€ 12,5", "fr-BE", "12.50")]
    [InlineData("1,234.50", "en-US", "1234.50")]
    [InlineData("1.500", "nl-BE", "1500")]       // thousands, not 1.5
    public void Reads_decimal_commas_and_points(string text, string locale, string expected)
    {
        var result = ValueConverter.Convert(Amount, [text], locale);
        Assert.True(result.Ok, result.Error);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), ((MoneyValue)result.Value!).Value);
    }

    [Theory]
    [InlineData("1.2.3", "nl-BE")]
    [InlineData("1,5,0", "en-US")]
    [InlineData("12,5", "en-US")]
    public void Refuses_numbers_it_would_have_to_guess(string text, string locale)
    {
        Assert.False(ValueConverter.Convert(Amount, [text], locale).Ok);
    }

    [Fact]
    public void Fixed_values_in_a_rule_only_accept_plain_numbers_and_iso_dates()
    {
        Assert.Equal(12.5m, ((MoneyValue)ValueConverter.Convert(Amount, ["12.5"], ValueConverter.Constant).Value!).Value);
        Assert.False(ValueConverter.Convert(Amount, ["12,5"], ValueConverter.Constant).Ok);
        Assert.False(ValueConverter.Convert(DateOnly, ["14/03/2026"], ValueConverter.Constant).Ok);
    }

    [Fact]
    public void A_choice_value_map_is_exclusive()
    {
        var map = new Dictionary<string, int> { ["single"] = 100000000 };
        Assert.False(ValueConverter.Convert(Kayak, ["Double kayak"], "nl-BE", map).Ok);
        Assert.False(ValueConverter.Convert(Kayak, ["100000001"], "nl-BE", map).Ok);
    }

    [Fact]
    public void Maps_choices_by_mapped_value_then_by_label()
    {
        var map = new Dictionary<string, int> { ["double"] = 100000001 };
        Assert.Equal(100000001, ((ChoiceValue)ValueConverter.Convert(Kayak, ["double"], "nl-BE", map).Value!).Value);
        // Without a map: the option's label (or number).
        Assert.Equal(100000000, ((ChoiceValue)ValueConverter.Convert(Kayak, ["single kayak"], "nl-BE").Value!).Value);
    }

    [Fact]
    public void Rejects_an_invalid_choice_value_and_lists_the_choices()
    {
        var result = ValueConverter.Convert(Kayak, ["triple"], "nl-BE", new Dictionary<string, int> { ["double"] = 100000001 });
        Assert.Equal("Column Kayak type has no mapped choice for 'triple'. Mapped values: double.", result.Error);
    }

    [Theory]
    [InlineData("on", true)]
    [InlineData("ja", true)]
    [InlineData("oui", true)]
    [InlineData("1", true)]
    [InlineData("nee", false)]
    public void Reads_booleans_in_several_languages(string text, bool expected)
    {
        var column = new ColumnInfo { LogicalName = "b", DisplayName = "Newsletter", Type = ColumnType.Boolean };
        Assert.Equal(expected, ValueConverter.Convert(column, [text], "nl-BE").Value);
    }

    [Fact]
    public void Unticked_checkbox_is_false_and_invert_flips_it()
    {
        var column = new ColumnInfo { LogicalName = "donotbulkemail", DisplayName = "Do not allow Bulk Emails", Type = ColumnType.Boolean };
        Assert.Equal(false, ValueConverter.Convert(column, [], "nl-BE").Value);
        Assert.Equal(true, ValueConverter.Convert(column, [], "nl-BE", invert: true).Value);
        Assert.Equal(false, ValueConverter.Convert(column, ["on"], "nl-BE", invert: true).Value);
    }

    [Fact]
    public void Joins_repeated_values_for_text_and_refuses_them_for_numbers()
    {
        var text = new ColumnInfo { LogicalName = "t", DisplayName = "Interests", Type = ColumnType.String, MaxLength = 100 };
        Assert.Equal("sea, river", ValueConverter.Convert(text, ["sea", " river "], "nl-BE").Value);
        Assert.False(ValueConverter.Convert(Amount, ["1", "2"], "nl-BE").Ok);
    }

    [Fact]
    public void Whitespace_only_is_empty()
    {
        Assert.True(ValueConverter.Convert(Amount, ["  "], "nl-BE").IsEmpty);
    }

    [Fact]
    public void Checks_whole_numbers_and_ranges()
    {
        var people = new ColumnInfo { LogicalName = "p", DisplayName = "People", Type = ColumnType.Integer, MinValue = 1, MaxValue = 10 };
        Assert.Equal(2, ValueConverter.Convert(people, ["2"], "nl-BE").Value);
        Assert.Equal("Column People expects a whole number, got '2,5'.", ValueConverter.Convert(people, ["2,5"], "nl-BE").Error);
        Assert.Equal("Column People accepts 1 to 10, got '11'.", ValueConverter.Convert(people, ["11"], "nl-BE").Error);
    }

    [Fact]
    public void Text_longer_than_the_column_fails()
    {
        var text = new ColumnInfo { LogicalName = "t", DisplayName = "Name", Type = ColumnType.String, MaxLength = 5 };
        Assert.Equal("Column Name allows 5 characters, got 6.", ValueConverter.Convert(text, ["abcdef"], "nl-BE").Error);
    }
}
