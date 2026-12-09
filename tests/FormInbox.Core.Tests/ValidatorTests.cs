using FormInbox.Core.Engine;
using FormInbox.Core.Rules;

namespace FormInbox.Core.Tests;

public class ValidatorTests
{
    private readonly FakeOrg _org = new();

    private List<Issue> Validate(RuleDefinition rule) => new RuleValidator(_org).Validate(rule);

    [Fact]
    public void The_kayak_rule_is_valid()
    {
        Assert.Empty(Validate(Rules.Kayak()));
    }

    [Fact]
    public void A_rule_targeting_systemuser_is_refused()
    {
        _org.Allowed["systemuser"] = FormInbox.Core.Metadata.TablePrivileges.All();
        var rule = new RuleDefinition { Main = new MainStep { Table = "systemuser" } };

        var issue = Assert.Single(Validate(rule));
        Assert.Equal("main.table", issue.Path);
        Assert.Equal("Form Inbox can't create Users: it's a system or security table.", issue.Message);
    }

    [Fact]
    public void Form_inbox_tables_are_refused_even_if_allowed()
    {
        _org.Tables["fmint_rule"] = new FormInbox.Core.Metadata.TableInfo { LogicalName = "fmint_rule", DisplayName = "Rule", Ownership = FormInbox.Core.Metadata.Ownership.Organization };
        _org.Allowed["fmint_rule"] = FormInbox.Core.Metadata.TablePrivileges.All();
        Assert.Contains(Validate(new RuleDefinition { Main = new MainStep { Table = "fmint_rule" } }), i => i.Message.Contains("system or security table"));
    }

    [Fact]
    public void A_table_missing_from_the_allowed_role_is_explained()
    {
        _org.Allowed.Remove("kyk_kayakrental");

        var issue = Assert.Single(Validate(Rules.Kayak()));
        Assert.Equal("Form Inbox isn't allowed to use Kayak rentals yet. Ask your admin to add Kayak rental to the role Form Inbox – allowed tables.", issue.Message);
    }

    [Fact]
    public void Missing_append_privileges_for_lookups_are_explained()
    {
        _org.Allowed["contact"].AppendTo = false;

        var issue = Assert.Single(Validate(Rules.Kayak()));
        Assert.Equal("main.mappings[4]", issue.Path);
        Assert.Contains("Append To privilege on Contact", issue.Message);
    }

    [Fact]
    public void Required_columns_must_be_mapped()
    {
        var rule = Rules.Kayak();
        rule.Main!.Mappings!.RemoveAll(m => m.Column == "kyk_startdate");
        rule.Contact!.Mappings!.RemoveAll(m => m.Column == "lastname");

        var messages = Validate(rule).Select(i => i.Message).ToList();
        Assert.Contains("Kayak rental needs a value for Start date. Add it to the mappings.", messages);
        Assert.Contains("Contact needs a value for Last Name. Add it to the mappings.", messages);
    }

    [Fact]
    public void Columns_types_and_choices_are_checked()
    {
        var rule = Rules.Kayak();
        rule.Main!.Mappings!.AddRange(
        [
            new Mapping { Column = "kyk_missing", Field = "x" },
            new Mapping { Column = "ownerid", Field = "x" },
            new Mapping { Column = "kyk_price", Lookup = LookupSource.Contact },
            new Mapping { Column = "kyk_people", Constant = "lots" },
        ]);
        rule.Main.Mappings[2].Choices!["triple"] = 999;

        var messages = Validate(rule).Select(i => i.Message).ToList();
        Assert.Contains("Kayak rental has no column 'kyk_missing'.", messages);
        Assert.Contains("Column ownerid is set by Dataverse and can't be filled from a form.", messages);
        Assert.Contains("Column Price isn't a lookup, so it can't link to the contact.", messages);
        Assert.Contains("Column People expects a whole number, got 'lots'.", messages);
        Assert.Contains("Column Kayak type has no choice with value 999 (mapped from 'triple').", messages);
    }

    [Fact]
    public void Lookup_targets_must_fit()
    {
        var rule = Rules.Kayak();
        rule.Account = new AccountStep { NameField = "company", Create = true };
        rule.Main!.Mappings!.Single(m => m.Column == "kyk_customer").Lookup = LookupSource.Account;

        Assert.Contains(Validate(rule), i => i.Message == "Column Customer can't point to a account; it accepts contact.");
    }

    [Fact]
    public void Owner_must_be_able_to_read_and_role_must_allow_assign()
    {
        var team = Guid.NewGuid();
        _org.OwnerCannotRead.Add((team, "kyk_kayakrental"));
        _org.Allowed["contact"].Assign = false;
        var rule = Rules.Kayak();
        rule.Owner = new OwnerStep { Type = "team", Id = team.ToString(), Name = "Bookings" };

        var messages = Validate(rule).Select(i => i.Message).ToList();
        Assert.Contains("Bookings can't read Kayak rentals, so it can't own them. Ask your admin to give it a security role.", messages);
        Assert.Contains(messages, m => m.Contains("assign Contacts"));
    }

    [Fact]
    public void Earlier_rule_with_fewer_conditions_hides_a_later_one()
    {
        var general = Rules.Row(Rules.Kayak(), "General", 1);
        var specific = Rules.Kayak();
        specific.When!.Add(new Condition { Type = ConditionType.Field, Field = "kayak", Op = ConditionOp.EqualTo, Value = "double" });

        var warnings = RuleValidator.HiddenBy(Guid.NewGuid(), 2, DateTime.UtcNow, specific, [general]);

        Assert.Equal("Rule 'General' comes first and matches everything this rule matches, so this rule never runs. Change the order or the conditions.", Assert.Single(warnings).Message);
    }

    [Fact]
    public void A_rule_never_hides_itself()
    {
        var saved = Rules.Row(Rules.Kayak(), "Kayak booking", 2);

        // The designer sends the edited rule's id with the draft; its own saved copy must not count as "earlier".
        Assert.Empty(RuleValidator.HiddenBy(saved.Id, saved.Order, saved.CreatedOn, Rules.Kayak(), [saved]));
    }

    [Fact]
    public void Definition_round_trips_through_json()
    {
        var json = Rules.Kayak().ToJson();
        var parsed = RuleDefinition.Parse(json);
        Assert.Equal(json, parsed.ToJson());
        Assert.Contains("\"schemaVersion\":1", json);
        Assert.Throws<RuleFormatException>(() => RuleDefinition.Parse("{not json"));
    }

    [Fact]
    public void Summary_reads_like_a_sentence()
    {
        Assert.Equal(
            "When email is not empty: find the contact by email or create one, create a kayak rental, copy the attachments, convert automatically.",
            Describe.Rule(Rules.Kayak(), "Kayak rental"));
    }
}
