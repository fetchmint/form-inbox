using FormInbox.Core.Engine;
using FormInbox.Core.Rules;

namespace FormInbox.Core.Tests;

/// <summary>Test data: the kayak booking rule and a submission for it.</summary>
public static class Rules
{
    public static RuleDefinition Kayak() => new()
    {
        When = [new Condition { Type = ConditionType.Field, Field = "email", Op = ConditionOp.NotEmpty }],
        Contact = new ContactStep
        {
            EmailField = "email",
            Mappings = [new Mapping { Column = "firstname", Field = "first_name" }, new Mapping { Column = "lastname", Field = "last_name" }],
        },
        Main = new MainStep
        {
            Table = "kyk_kayakrental",
            Mappings =
            [
                new Mapping { Column = "kyk_name", Field = "last_name" },
                new Mapping { Column = "kyk_startdate", Field = "date" },
                new Mapping { Column = "kyk_kayaktype", Field = "kayak", Choices = new() { ["single"] = 100000000, ["double"] = 100000001 } },
                new Mapping { Column = "kyk_newsletter", Field = "newsletter" },
                new Mapping { Column = "kyk_customer", Lookup = LookupSource.Contact },
            ],
        },
        Attachments = true,
        Finish = FinishMode.Convert,
    };

    public static SubmissionInput KayakSubmission(Action<Dictionary<string, string[]>>? change = null)
    {
        var fields = new Dictionary<string, string[]>
        {
            ["email"] = ["jan@example.be"],
            ["first_name"] = ["Jan"],
            ["last_name"] = ["Peeters"],
            ["date"] = ["14/03/2026"],
            ["kayak"] = ["double"],
            ["newsletter"] = ["on"],
        };
        change?.Invoke(fields);
        return new SubmissionInput
        {
            Id = Guid.NewGuid(),
            Source = "direct",
            Locale = "nl-BE",
            Payload = new Payload { Fields = fields, Files = [new PayloadFile { Index = 0, Field = "booking", FileName = "booking.pdf", ContentType = "application/pdf", Size = 1000 }] },
        };
    }

    public static RuleRow Row(RuleDefinition rule, string name = "Bookings", int order = 1, bool active = true) =>
        new() { Id = Guid.NewGuid(), Name = name, Order = order, Active = active, CreatedOn = DateTime.UtcNow, Definition = rule.ToJson() };
}
