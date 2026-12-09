using FormInbox.Core.Engine;
using FormInbox.Core.Rules;

namespace FormInbox.Core.Tests;

public class WordsTests
{
    [Theory]
    [InlineData("account", "an")]
    [InlineData("Opportunity", "an")]
    [InlineData("incident report", "an")]
    [InlineData("kayak rental", "a")]
    [InlineData("case", "a")]
    [InlineData("user", "a")]
    [InlineData("unit booking", "a")]
    [InlineData("hour sheet", "an")]
    [InlineData("European order", "a")]
    public void Picks_a_or_an_by_sound(string word, string expected)
    {
        Assert.Equal(expected, Words.Article(word));
    }

    [Fact]
    public void English_labels_are_lower_cased_and_get_an_article()
    {
        Assert.Equal("an account", Words.A("Account", english: true));
        Assert.Equal("created kayak rental Claes", Words.Action("created", "Kayak rental", true, "Claes"));
    }

    [Fact]
    public void Labels_without_English_stay_as_quoted_names()
    {
        Assert.Equal("a record in \"Aanvraag\"", Words.A("\"Aanvraag\"", english: false));
        Assert.Equal("created a record in \"Aanvraag\" (No heating)", Words.Action("created", "\"Aanvraag\"", false, "No heating"));
    }

    [Fact]
    public void Rule_summary_never_mixes_in_a_foreign_word()
    {
        var rule = new RuleDefinition { Contact = new ContactStep(), Main = new MainStep { Table = "incident" } };

        Assert.Equal("Always: find the contact by email or create one, create a record in \"Aanvraag\", convert automatically.",
            Describe.Rule(rule, "\"Aanvraag\"", englishLabel: false));
        Assert.Equal("Always: find the contact by email or create one, create an opportunity, convert automatically.",
            Describe.Rule(new RuleDefinition { Contact = new ContactStep(), Main = new MainStep { Table = "opportunity" } }, "Opportunity"));
    }

    [Fact]
    public void Plan_outcome_quotes_a_table_without_English_label()
    {
        var org = new FakeOrg();
        org.Tables["incident"].DisplayName = "\"Aanvraag\"";
        org.Tables["incident"].EnglishLabels = false;
        var rule = new RuleDefinition
        {
            Contact = new ContactStep { Mappings = [new Mapping { Column = "lastname", Field = "last_name" }] },
            Main = new MainStep { Table = "incident", Mappings = [new Mapping { Column = "title", Field = "problem" }, new Mapping { Column = "customerid", Lookup = LookupSource.Contact }] },
        };
        var input = Rules.KayakSubmission(f => f["problem"] = ["No heating"]);

        var result = new Planner(org).Evaluate(input, [Rules.Row(rule)]);

        Assert.Equal("Would create contact Peeters and create a record in \"Aanvraag\" (No heating).", result.Outcome);
        Assert.Contains("Main record: a new record in \"Aanvraag\" will be created.", result.Trace.Steps);
    }
}
