using System.Collections.Generic;
using System.Linq;
using FormInbox.Core.Rules;

namespace FormInbox.Core.Engine
{
    /// <summary>Plain-language text for conditions, plans and rule summaries.</summary>
    public static class Describe
    {
        public static string Condition(Condition c)
        {
            switch (c.Type)
            {
                case ConditionType.Source: return c.Value == "api" ? "source is API" : "source is website form";
                case ConditionType.Contact: return c.Op == ConditionOp.NotExists ? "no contact with this email exists" : "a contact with this email exists";
            }
            var field = string.IsNullOrWhiteSpace(c.Field) ? "(field)" : c.Field!.Trim();
            switch (c.Op)
            {
                case ConditionOp.Empty: return $"{field} is empty";
                case ConditionOp.NotEmpty: return $"{field} is not empty";
                case ConditionOp.EqualTo: return $"{field} equals '{c.Value}'";
                case ConditionOp.Contains: return $"{field} contains '{c.Value}'";
                case ConditionOp.IsOneOf: return $"{field} is one of {string.Join(", ", c.Values ?? new List<string>())}";
                default: return $"{field} ?";
            }
        }

        /// <summary>"Created contact Jan Peeters, linked account Peeters BV and created Kayak rental."</summary>
        public static string Plan(Plan plan, bool done)
        {
            var parts = plan.Records
                .OrderBy(r => r.Step == "contact" ? 0 : r.Step == "account" ? 1 : 2)
                .Select(r => Words.Action(r.IsNew ? (done ? "created" : "create") : (done ? "linked" : "link"), r.TableLabel, r.TableLabelIsEnglish, r.Label))
                .ToList();
            if (parts.Count == 0) return done ? "Nothing was created." : "Nothing would be created.";
            var sentence = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts.Last();
            if (plan.AttachmentTarget != null) sentence += done ? "; attachments are being copied" : "; copy attachments";
            return (done ? "" : "Would ") + (done ? char.ToUpperInvariant(sentence[0]) + sentence.Substring(1) : sentence) + ".";
        }

        /// <summary>The summary text stored on the Rule (generated on save).</summary>
        public static string Rule(RuleDefinition rule, string? mainTableLabel, bool englishLabel = true)
        {
            var when = rule.Conditions.Count == 0 ? "Always" : "When " + string.Join(" and ", rule.Conditions.Select(Condition));
            if (rule.Spam) return when + ": mark as spam.";
            var then = new List<string>();
            if (rule.Contact != null)
            {
                var also = rule.Contact.AlsoMatch == AlsoMatch.Phone ? " and phone" : rule.Contact.AlsoMatch == AlsoMatch.LastName ? " and last name" : "";
                then.Add($"find the contact by email{also} or create one");
            }
            if (rule.Account != null)
            {
                var ways = new List<string>();
                if (rule.Account.UseContactParent) ways.Add("use the contact's account");
                if (!string.IsNullOrWhiteSpace(rule.Account.NameField)) ways.Add(rule.Account.Create ? $"find or create the account named in {rule.Account.NameField}" : $"find the account named in {rule.Account.NameField}");
                then.Add(string.Join(", else ", ways));
            }
            if (rule.Main != null) then.Add("create " + (mainTableLabel == null ? Words.A(rule.Main.Table, true) : Words.A(mainTableLabel, englishLabel)));
            if (rule.Attachments) then.Add("copy the attachments");
            if (rule.Owner != null) then.Add($"assign to {rule.Owner.Name ?? "the chosen owner"}");
            then.Add(rule.AutoConvert ? "convert automatically" : "send for review");
            return when + ": " + string.Join(", ", then) + ".";
        }
    }
}
