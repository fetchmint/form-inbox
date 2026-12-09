using FormInbox.Core.Conversion;
using FormInbox.Core.Engine;
using FormInbox.Core.Rules;

namespace FormInbox.Core.Tests;

public class PlannerTests
{
    private readonly FakeOrg _org = new();

    private Evaluation Evaluate(RuleDefinition rule, SubmissionInput? submission = null, bool manual = false) =>
        new Planner(_org).Evaluate(submission ?? Rules.KayakSubmission(), [Rules.Row(rule)], manual: manual);

    [Fact]
    public void New_customer_creates_contact_and_kayak_rental_linked_together()
    {
        var result = Evaluate(Rules.Kayak());

        Assert.Equal(SubmissionStatus.Converted, result.Status);
        Assert.True(result.Plan!.Contact!.IsNew);
        Assert.Equal("Jan Peeters", result.Plan.Contact.Label);
        Assert.Equal("main", result.Plan.AttachmentTarget);
        Assert.Equal("Would create contact Jan Peeters and create kayak rental Peeters; copy attachments.", result.Outcome);
        Assert.Equal("jan@example.be", result.SenderEmail);

        var records = PlanExecutor.Execute(result.Plan, _org);
        Assert.Equal(["contact", "kyk_kayakrental"], _org.Created.Select(c => c.Table));
        var rental = _org.Created[1].Values;
        Assert.Equal(new DateTime(2026, 3, 14), rental["kyk_startdate"]);
        Assert.Equal(100000001, ((ChoiceValue)rental["kyk_kayaktype"]!).Value);
        Assert.Equal(true, rental["kyk_newsletter"]);
        Assert.Equal(_org.Created[0].Id, ((LookupValue)rental["kyk_customer"]!).Id);
        Assert.All(records, r => Assert.Equal("created", r.Action));
        Assert.Equal(["Contact", "Kayak rental"], records.Select(r => r.TableLabel));
        Assert.Contains("\"tableLabel\":\"Kayak rental\"", Json.Serialize(records));
    }

    [Fact]
    public void Existing_contact_is_linked_and_never_updated()
    {
        var id = _org.AddContact(" JAN@example.be ".Trim(), "Jan", "Peeters");
        var result = Evaluate(Rules.Kayak());
        PlanExecutor.Execute(result.Plan!, _org);

        Assert.Equal(id, result.Plan!.Contact!.ExistingId);
        Assert.Equal(["kyk_kayakrental"], _org.Created.Select(c => c.Table));
    }

    [Fact]
    public void Multiple_matching_contacts_need_attention()
    {
        _org.AddContact("jan@example.be", "Jan", "Peeters");
        _org.AddContact("jan@example.be", "Jan", "Janssens");

        var result = Evaluate(Rules.Kayak());

        Assert.Equal(SubmissionStatus.NeedsAttention, result.Status);
        Assert.Equal("2 contacts match jan@example.be. Merge them or handle this submission by hand.", result.Outcome);
    }

    [Fact]
    public void Matching_on_last_name_too_ignores_a_namesake_email()
    {
        _org.AddContact("jan@example.be", "Jan", "Janssens");
        var rule = Rules.Kayak();
        rule.Contact!.AlsoMatch = AlsoMatch.LastName;

        var result = Evaluate(rule);

        Assert.True(result.Plan!.Contact!.IsNew);
    }

    [Fact]
    public void Invalid_value_fails_with_the_reason()
    {
        var result = Evaluate(Rules.Kayak(), Rules.KayakSubmission(f => f["date"] = ["31/02/2026"]));

        Assert.Equal(SubmissionStatus.Failed, result.Status);
        Assert.Equal("Column Start date expects a date, got '31/02/2026'.", result.Outcome);
    }

    [Fact]
    public void Invalid_choice_value_fails()
    {
        var result = Evaluate(Rules.Kayak(), Rules.KayakSubmission(f => f["kayak"] = ["triple"]));

        Assert.Equal(SubmissionStatus.Failed, result.Status);
        Assert.StartsWith("Column Kayak type has no mapped choice for 'triple'.", result.Outcome);
    }

    [Fact]
    public void No_matching_rule_needs_attention_with_a_trace()
    {
        var result = Evaluate(Rules.Kayak(), Rules.KayakSubmission(f => f.Remove("email")));

        Assert.Equal(SubmissionStatus.NeedsAttention, result.Status);
        Assert.Equal("No active rule matches this submission.", result.Outcome);
        var condition = Assert.Single(result.Trace.Rules.Single().Conditions);
        Assert.Equal("email is not empty", condition.Text);
        Assert.False(condition.Result);
    }

    [Fact]
    public void First_active_rule_in_order_wins()
    {
        var spam = new RuleDefinition { When = [new Condition { Type = ConditionType.Field, Field = "website", Op = ConditionOp.NotEmpty }], Spam = true };
        var rules = new[] { Rules.Row(Rules.Kayak(), "Bookings", 2), Rules.Row(spam, "Honeypot", 1) };

        var trap = new Planner(_org).Evaluate(Rules.KayakSubmission(f => f["website"] = ["http://spam"]), rules);
        var real = new Planner(_org).Evaluate(Rules.KayakSubmission(f => f["website"] = ["  "]), rules);

        Assert.Equal(SubmissionStatus.Spam, trap.Status);
        Assert.Equal("Marked as spam by rule 'Honeypot'.", trap.Outcome);
        Assert.Equal(SubmissionStatus.Converted, real.Status);
    }

    [Fact]
    public void Inactive_rules_are_skipped()
    {
        var result = new Planner(_org).Evaluate(Rules.KayakSubmission(), [Rules.Row(Rules.Kayak(), active: false)]);
        Assert.Equal(SubmissionStatus.NeedsAttention, result.Status);
    }

    [Fact]
    public void Review_rules_wait_for_a_person_unless_converted_by_hand()
    {
        var rule = Rules.Kayak();
        rule.Finish = FinishMode.Review;

        var automatic = Evaluate(rule);
        var manual = Evaluate(rule, manual: true);

        Assert.Equal(SubmissionStatus.NeedsAttention, automatic.Status);
        Assert.NotNull(automatic.RuleId);
        Assert.Equal(SubmissionStatus.Converted, manual.Status);
    }

    [Fact]
    public void Conditions_cover_equals_contains_one_of_and_source()
    {
        var rule = Rules.Kayak();
        rule.When =
        [
            new Condition { Type = ConditionType.Field, Field = "kayak", Op = ConditionOp.EqualTo, Value = "DOUBLE" },
            new Condition { Type = ConditionType.Field, Field = "email", Op = ConditionOp.Contains, Value = "@example" },
            new Condition { Type = ConditionType.Field, Field = "kayak", Op = ConditionOp.IsOneOf, Values = ["single", "double"] },
            new Condition { Type = ConditionType.Source, Value = "direct" },
            new Condition { Type = ConditionType.Contact, Op = ConditionOp.NotExists },
        ];
        Assert.Equal(SubmissionStatus.Converted, Evaluate(rule).Status);

        rule.When.Add(new Condition { Type = ConditionType.Source, Value = "api" });
        Assert.Equal(SubmissionStatus.NeedsAttention, Evaluate(rule).Status);
    }

    [Fact]
    public void Account_is_found_or_created_and_set_as_parent_of_a_new_contact()
    {
        var rule = Rules.Kayak();
        rule.Account = new AccountStep { UseContactParent = true, NameField = "company", Create = true };
        var result = Evaluate(rule, Rules.KayakSubmission(f => f["company"] = ["Peeters BV"]));
        PlanExecutor.Execute(result.Plan!, _org);

        Assert.Equal(["account", "contact", "kyk_kayakrental"], _org.Created.Select(c => c.Table));
        Assert.Equal(_org.Created[0].Id, ((LookupValue)_org.Created[1].Values["parentcustomerid"]!).Id);
    }

    [Fact]
    public void Existing_contact_brings_its_parent_account()
    {
        var accountId = _org.AddAccount("Peeters BV");
        _org.AddContact("jan@example.be", "Jan", "Peeters", account: accountId);
        var rule = Rules.Kayak();
        rule.Account = new AccountStep { UseContactParent = true, NameField = "company", Create = true };

        var result = Evaluate(rule, Rules.KayakSubmission(f => f["company"] = ["Other company"]));

        Assert.Equal(accountId, result.Plan!.Account!.ExistingId);
    }

    [Fact]
    public void Two_accounts_with_the_same_name_need_attention()
    {
        _org.AddAccount("Peeters BV");
        _org.AddAccount("Peeters BV");
        var rule = Rules.Kayak();
        rule.Account = new AccountStep { NameField = "company", Create = true };

        Assert.Equal(SubmissionStatus.NeedsAttention, Evaluate(rule, Rules.KayakSubmission(f => f["company"] = ["Peeters BV"])).Status);
    }

    [Fact]
    public void Owner_is_set_on_every_new_record()
    {
        var team = Guid.NewGuid();
        var rule = Rules.Kayak();
        rule.Owner = new OwnerStep { Type = "team", Id = team.ToString(), Name = "Bookings" };
        PlanExecutor.Execute(Evaluate(rule).Plan!, _org);

        Assert.All(_org.Created, c => Assert.Equal(team, ((LookupValue)c.Values["ownerid"]!).Id));
    }

    [Fact]
    public void Empty_required_field_fails()
    {
        var result = Evaluate(Rules.Kayak(), Rules.KayakSubmission(f => f["date"] = [""]));
        Assert.Equal(SubmissionStatus.Failed, result.Status);
        Assert.Equal("Kayak rental needs a value for Start date, but field 'date' is empty.", result.Outcome);
    }

    [Fact]
    public void Contact_without_email_needs_attention()
    {
        var rule = Rules.Kayak();
        rule.When = [];
        var result = Evaluate(rule, Rules.KayakSubmission(f => f.Remove("email")));
        Assert.Equal(SubmissionStatus.NeedsAttention, result.Status);
    }
}
