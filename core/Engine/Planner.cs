using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FormInbox.Core.Conversion;
using FormInbox.Core.Metadata;
using FormInbox.Core.Rules;

namespace FormInbox.Core.Engine
{
    /// <summary>A submission as the engine sees it.</summary>
    public sealed class SubmissionInput
    {
        public Guid Id { get; set; }
        public Payload Payload { get; set; } = new Payload();
        /// <summary><c>direct</c> or <c>api</c>.</summary>
        public string Source { get; set; } = "direct";
        public string? Locale { get; set; }
    }

    /// <summary>The decision for one submission: a status, a plain-language outcome and, when converting, a plan.</summary>
    public sealed class Evaluation
    {
        public int Status { get; set; }
        public string Outcome { get; set; } = "";
        public Guid? RuleId { get; set; }
        public string? RuleName { get; set; }
        public Trace Trace { get; set; } = new Trace();
        public Plan? Plan { get; set; }
        public string? SenderEmail { get; set; }
        public List<Issue> Errors { get; set; } = new List<Issue>();

        /// <summary>True when the plan should be executed (status will be Converted).</summary>
        public bool Converts => Status == SubmissionStatus.Converted && Plan != null;
    }

    /// <summary>
    /// Picks the rule and builds the plan. Read-only: it never writes, so TestRule's dry run and
    /// ConvertSubmission use exactly the same decisions.
    /// </summary>
    public sealed class Planner
    {
        private readonly IOrgGateway _gateway;
        private readonly RuleValidator _validator;
        private readonly Dictionary<string, IReadOnlyList<ContactMatch>> _contactCache = new Dictionary<string, IReadOnlyList<ContactMatch>>();

        public Planner(IOrgGateway gateway)
        {
            _gateway = gateway;
            _validator = new RuleValidator(gateway);
        }

        public RuleValidator Validator => _validator;

        /// <param name="rules">The web form's rules (any order; inactive ones are skipped unless forced).</param>
        /// <param name="forcedRuleId">A rule chosen by a person (manual Convert); its conditions are traced but not required.</param>
        /// <param name="manual">A person clicked Convert: "send for review" rules convert too.</param>
        public Evaluation Evaluate(SubmissionInput submission, IEnumerable<RuleRow> rules, Guid? forcedRuleId = null, bool manual = false)
        {
            var result = new Evaluation();
            var ordered = rules.OrderBy(r => r.Order).ThenBy(r => r.CreatedOn).ToList();
            var candidates = forcedRuleId.HasValue ? ordered.Where(r => r.Id == forcedRuleId.Value).ToList() : ordered.Where(r => r.Active).ToList();

            RuleRow? matchedRow = null;
            RuleDefinition? matched = null;
            foreach (var row in candidates)
            {
                var trace = new RuleTrace { RuleId = row.Id.ToString(), Name = row.Name };
                result.Trace.Rules.Add(trace);
                RuleDefinition rule;
                try
                {
                    rule = RuleDefinition.Parse(row.Definition);
                }
                catch (RuleFormatException ex)
                {
                    trace.Conditions.Add(new ConditionTrace { Text = ex.Message, Result = false });
                    if (forcedRuleId.HasValue) return Finish(result, SubmissionStatus.Failed, $"Rule '{row.Name}' can't run: {ex.Message}", row, null);
                    continue;
                }

                trace.Matched = true;
                foreach (var condition in rule.Conditions)
                {
                    var ok = Check(condition, rule, submission);
                    trace.Conditions.Add(new ConditionTrace { Text = Describe.Condition(condition), Result = ok });
                    trace.Matched &= ok;
                }

                if (trace.Matched || forcedRuleId.HasValue)
                {
                    matchedRow = row;
                    matched = rule;
                    if (forcedRuleId.HasValue && !trace.Matched) result.Trace.Steps.Add($"Rule '{row.Name}' was chosen by hand.");
                    break;
                }
            }

            result.SenderEmail = SenderEmail(submission.Payload, matched);

            if (matchedRow == null || matched == null)
            {
                return Finish(result, SubmissionStatus.NeedsAttention,
                    forcedRuleId.HasValue ? "The chosen rule no longer exists." : "No active rule matches this submission.", null, null);
            }

            result.Errors = _validator.Validate(matched);
            if (result.Errors.Count > 0)
            {
                return Finish(result, SubmissionStatus.Failed, $"Rule '{matchedRow.Name}' can't run: {string.Join(" ", result.Errors.Select(e => e.Message))}", matchedRow, null);
            }

            if (matched.Spam)
            {
                result.Trace.Steps.Add("Spam: marked as spam.");
                return Finish(result, SubmissionStatus.Spam, $"Marked as spam by rule '{matchedRow.Name}'.", matchedRow, null);
            }

            var plan = new Plan();
            var problem = PlanContact(matched, submission, plan, result.Trace)
                          ?? PlanAccount(matched, submission, plan, result.Trace)
                          ?? PlanMain(matched, submission, plan, result.Trace);
            if (problem != null)
            {
                return Finish(result, problem.Value.Key, problem.Value.Value, matchedRow, plan);
            }

            if (plan.Contact != null && plan.Contact.IsNew && plan.Account != null)
            {
                plan.Contact.Values.Add(new PlannedValue("parentcustomerid", "Company Name", Lookup(plan.Account), plan.Account.Label));
            }

            if (matched.Attachments && submission.Payload.Files.Count > 0)
            {
                plan.AttachmentTarget = plan.Main != null ? "main" : "contact";
                var target = plan.Main ?? plan.Contact!;
                result.Trace.Steps.Add($"Attachments: {submission.Payload.Files.Count} file(s) will be copied to {Words.The(target.TableLabel, target.TableLabelIsEnglish)}.");
            }

            if (matched.Owner != null && Guid.TryParse(matched.Owner.Id, out var ownerId))
            {
                var owner = new LookupValue(matched.Owner.Type, ownerId);
                foreach (var record in plan.Records.Where(r => r.IsNew && OwnedByUser(r.Table)))
                {
                    record.Values.Add(new PlannedValue("ownerid", "Owner", owner, matched.Owner.Name ?? matched.Owner.Id));
                }
                result.Trace.Steps.Add($"Owner: {matched.Owner.Name ?? matched.Owner.Id}.");
            }

            if (!matched.AutoConvert && !manual)
            {
                result.Trace.Steps.Add("Finish: send for review.");
                return Finish(result, SubmissionStatus.NeedsAttention, $"Rule '{matchedRow.Name}' sends submissions for review. Check it and click Convert.", matchedRow, plan);
            }

            result.Trace.Steps.Add("Finish: convert.");
            return Finish(result, SubmissionStatus.Converted, Describe.Plan(plan, done: false), matchedRow, plan);
        }

        private bool OwnedByUser(string table) => _validator.Table(table)?.Ownership == Ownership.User;

        private static Evaluation Finish(Evaluation result, int status, string outcome, RuleRow? rule, Plan? plan)
        {
            result.Status = status;
            result.Outcome = outcome;
            result.RuleId = rule?.Id;
            result.RuleName = rule?.Name;
            result.Plan = plan;
            return result;
        }

        private bool Check(Condition condition, RuleDefinition rule, SubmissionInput submission)
        {
            switch (condition.Type)
            {
                case ConditionType.Source:
                    return string.Equals(condition.Value, submission.Source, StringComparison.OrdinalIgnoreCase);
                case ConditionType.Contact:
                    var contacts = Contacts(rule, submission, out var missingField);
                    if (missingField != null) return false; // Neither existence nor absence is known.
                    var exists = contacts.Count > 0;
                    return condition.Op == ConditionOp.NotExists ? !exists : exists;
            }

            var values = submission.Payload.Values(condition.Field).Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).ToList();
            switch (condition.Op)
            {
                case ConditionOp.Empty: return values.Count == 0;
                case ConditionOp.NotEmpty: return values.Count > 0;
                case ConditionOp.EqualTo: return values.Any(v => string.Equals(v, (condition.Value ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
                case ConditionOp.Contains:
                    var needle = (condition.Value ?? "").Trim();
                    return needle.Length > 0 && values.Any(v => v.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0);
                case ConditionOp.IsOneOf:
                    var options = (condition.Values ?? new List<string>()).Select(o => o.Trim()).ToList();
                    return values.Any(v => options.Any(o => string.Equals(o, v, StringComparison.OrdinalIgnoreCase)));
                default: return false;
            }
        }

        private IReadOnlyList<ContactMatch> Contacts(RuleDefinition rule, SubmissionInput submission, out string? missingField)
        {
            missingField = null;
            var step = rule.Contact;
            var email = First(submission.Payload, step?.EmailField ?? "email");
            if (email == null) return new ContactMatch[0];
            // A null filter tells Dataverse to match by email alone. Never drop a configured criterion.
            var field = step?.AlsoMatch == AlsoMatch.Phone ? step.PhoneField
                : step?.AlsoMatch == AlsoMatch.LastName ? step.Mappings?.FirstOrDefault(m => m.Column == "lastname")?.Field
                : null;
            var extra = field == null ? null : First(submission.Payload, field);
            if (field != null && extra == null)
            {
                missingField = field;
                return new ContactMatch[0];
            }
            var phone = step?.AlsoMatch == AlsoMatch.Phone ? extra : null;
            var lastName = step?.AlsoMatch == AlsoMatch.LastName ? extra : null;
            var key = string.Join("\n", email.ToLowerInvariant(), phone ?? "", (lastName ?? "").ToLowerInvariant());
            if (!_contactCache.TryGetValue(key, out var found))
            {
                found = _gateway.FindContacts(email, phone, lastName);
                _contactCache[key] = found;
            }
            return found;
        }

        private KeyValuePair<int, string>? PlanContact(RuleDefinition rule, SubmissionInput submission, Plan plan, Trace trace)
        {
            var step = rule.Contact;
            if (step == null) return null;
            var email = First(submission.Payload, step.EmailField);
            if (email == null)
            {
                return Problem(SubmissionStatus.NeedsAttention, $"The contact step needs an email address, but field '{step.EmailField}' is empty.");
            }

            var table = _validator.Table("contact")!;
            var criteria = step.AlsoMatch == AlsoMatch.Phone ? "email and phone"
                : step.AlsoMatch == AlsoMatch.LastName ? "email and last name" : "email";
            var matches = Contacts(rule, submission, out var missingField);
            if (missingField != null)
            {
                return Problem(SubmissionStatus.NeedsAttention, $"The contact step also matches on '{missingField}', but that field is empty.");
            }
            if (matches.Count > 1)
            {
                trace.Steps.Add($"Contact: {matches.Count} contacts match {email}.");
                return Problem(SubmissionStatus.NeedsAttention, $"{matches.Count} contacts match {email}. Merge them or handle this submission by hand.");
            }
            if (matches.Count == 1)
            {
                var match = matches[0];
                plan.Contact = new PlannedRecord { Step = "contact", Table = "contact", TableLabel = table.DisplayName, TableLabelIsEnglish = table.EnglishLabels, Label = match.Label, ExistingId = match.Id };
                trace.Steps.Add($"Contact: found {match.Label} by {criteria}; linked, not updated.");
                return null;
            }

            var record = new PlannedRecord { Step = "contact", Table = "contact", TableLabel = table.DisplayName, TableLabelIsEnglish = table.EnglishLabels };
            record.Values.Add(new PlannedValue("emailaddress1", table.Column("emailaddress1")?.Label ?? "Email", email, email));
            var phone = First(submission.Payload, step.PhoneField);
            var mappings = step.Mappings ?? new List<Mapping>();
            if (phone != null && mappings.All(m => m.Column != "telephone1"))
            {
                record.Values.Add(new PlannedValue("telephone1", table.Column("telephone1")?.Label ?? "Phone", phone, phone));
            }
            var problem = MapValues(table, mappings, submission, record, plan);
            if (problem != null) return problem;
            var first = record.Values.FirstOrDefault(v => v.Column == "firstname")?.Display;
            var last = record.Values.FirstOrDefault(v => v.Column == "lastname")?.Display;
            record.Label = string.Join(" ", new[] { first, last }.Where(s => !string.IsNullOrEmpty(s)));
            if (record.Label.Length == 0) record.Label = email;
            plan.Contact = record;
            trace.Steps.Add($"Contact: no match by {criteria}. A new contact will be created.");
            return null;
        }

        private KeyValuePair<int, string>? PlanAccount(RuleDefinition rule, SubmissionInput submission, Plan plan, Trace trace)
        {
            var step = rule.Account;
            if (step == null) return null;
            var table = _validator.Table("account")!;

            if (step.UseContactParent && plan.Contact != null && !plan.Contact.IsNew)
            {
                var parent = Contacts(rule, submission, out _).FirstOrDefault();
                if (parent?.ParentAccountId != null)
                {
                    plan.Account = new PlannedRecord { Step = "account", Table = "account", TableLabel = table.DisplayName, TableLabelIsEnglish = table.EnglishLabels, Label = parent.ParentAccountName ?? "", ExistingId = parent.ParentAccountId };
                    trace.Steps.Add($"Account: using the contact's account {parent.ParentAccountName}.");
                    return null;
                }
            }

            var name = First(submission.Payload, step.NameField);
            if (name == null)
            {
                trace.Steps.Add("Account: no company name given; skipped.");
                return null;
            }

            var accounts = _gateway.FindAccountsByName(name);
            if (accounts.Count > 1)
            {
                trace.Steps.Add($"Account: {accounts.Count} accounts are named {name}.");
                return Problem(SubmissionStatus.NeedsAttention, $"{accounts.Count} accounts are named '{name}'. Merge them or handle this submission by hand.");
            }
            if (accounts.Count == 1)
            {
                plan.Account = new PlannedRecord { Step = "account", Table = "account", TableLabel = table.DisplayName, TableLabelIsEnglish = table.EnglishLabels, Label = accounts[0].Label, ExistingId = accounts[0].Id };
                trace.Steps.Add($"Account: found {accounts[0].Label} by name.");
                return null;
            }
            if (!step.Create)
            {
                trace.Steps.Add($"Account: no account named {name}; skipped.");
                return null;
            }

            var record = new PlannedRecord { Step = "account", Table = "account", TableLabel = table.DisplayName, TableLabelIsEnglish = table.EnglishLabels, Label = name };
            var nameColumn = table.Column(table.PrimaryNameAttribute);
            if (nameColumn?.MaxLength != null && name.Length > nameColumn.MaxLength.Value)
            {
                return Problem(SubmissionStatus.Failed, $"Column {nameColumn.Label} allows {nameColumn.MaxLength.Value} characters, got {name.Length}.");
            }
            record.Values.Add(new PlannedValue(string.IsNullOrEmpty(table.PrimaryNameAttribute) ? "name" : table.PrimaryNameAttribute, nameColumn?.Label ?? "Account Name", name, name));
            plan.Account = record;
            trace.Steps.Add($"Account: no account named {name}; a new one will be created.");
            return null;
        }

        private KeyValuePair<int, string>? PlanMain(RuleDefinition rule, SubmissionInput submission, Plan plan, Trace trace)
        {
            if (rule.Main == null) return null;
            var table = _validator.Table(rule.Main.Table.Trim())!;
            var record = new PlannedRecord { Step = "main", Table = table.LogicalName, TableLabel = table.DisplayName, TableLabelIsEnglish = table.EnglishLabels };
            var problem = MapValues(table, rule.Main.Mappings ?? new List<Mapping>(), submission, record, plan);
            if (problem != null) return problem;
            record.Label = record.Values.FirstOrDefault(v => string.Equals(v.Column, table.PrimaryNameAttribute, StringComparison.OrdinalIgnoreCase))?.Display ?? table.DisplayName;
            plan.Main = record;
            trace.Steps.Add($"Main record: {Words.ANew(table.DisplayName, table.EnglishLabels)} will be created.");
            return null;
        }

        private KeyValuePair<int, string>? MapValues(TableInfo table, IEnumerable<Mapping> mappings, SubmissionInput submission, PlannedRecord record, Plan plan)
        {
            foreach (var m in mappings)
            {
                var column = table.Column(m.Column)!;
                var required = column.RequiredLevel == RequiredLevel.SystemRequired || column.RequiredLevel == RequiredLevel.ApplicationRequired;

                if (!string.IsNullOrWhiteSpace(m.Lookup))
                {
                    var target = m.Lookup == LookupSource.Contact ? plan.Contact : plan.Account;
                    if (target == null)
                    {
                        if (required) return Problem(SubmissionStatus.NeedsAttention, $"{table.DisplayName} needs {Words.Article(m.Lookup!)} {m.Lookup} for {column.Label}, but none was found or created.");
                        continue;
                    }
                    record.Values.Add(new PlannedValue(column.LogicalName, column.Label, Lookup(target), target.Label + (target.IsNew ? " (new)" : "")));
                    continue;
                }

                var values = m.Constant != null ? new[] { m.Constant } : submission.Payload.Values(m.Field);
                var locale = m.Constant != null ? ValueConverter.Constant : submission.Locale;
                var converted = ValueConverter.Convert(column, values, locale, m.Choices, m.Invert);
                if (!converted.Ok) return Problem(SubmissionStatus.Failed, converted.Error!);
                if (converted.IsEmpty)
                {
                    if (required) return Problem(SubmissionStatus.Failed, $"{table.DisplayName} needs a value for {column.Label}, but field '{m.Field}' is empty.");
                    continue;
                }
                record.Values.Add(new PlannedValue(column.LogicalName, column.Label, converted.Value, Display(column, converted.Value)));
            }
            return null;
        }

        private static object Lookup(PlannedRecord target) =>
            target.IsNew ? (object)new PlannedLookup(target.Step) : new LookupValue(target.Table, target.ExistingId!.Value);

        private static string Display(ColumnInfo column, object? value)
        {
            switch (value)
            {
                case ChoiceValue choice: return column.Options.FirstOrDefault(o => o.Value == choice.Value)?.Label ?? choice.ToString();
                case bool b: return b ? "Yes" : "No";
                case DateTime d: return column.DateOnly || d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                case decimal n: return n.ToString(CultureInfo.InvariantCulture);
                case double n: return n.ToString(CultureInfo.InvariantCulture);
                default: return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            }
        }

        private static KeyValuePair<int, string>? Problem(int status, string message) => new KeyValuePair<int, string>(status, message);

        private static string? First(Payload payload, string? field) =>
            payload.Values(field).Select(v => (v ?? "").Trim()).FirstOrDefault(v => v.Length > 0);

        /// <summary>The rule's email field, else the first field named like "email" that holds an address.</summary>
        public static string? SenderEmail(Payload payload, RuleDefinition? rule)
        {
            var fromRule = rule?.Contact != null ? First(payload, rule.Contact.EmailField) : null;
            if (fromRule != null) return Truncate(fromRule, 320);
            foreach (var field in payload.Fields.Where(f => f.Key.IndexOf("mail", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                var value = (field.Value ?? new string[0]).Select(v => (v ?? "").Trim()).FirstOrDefault(v => v.Contains("@"));
                if (value != null) return Truncate(value, 320);
            }
            return null;
        }

        private static string Truncate(string value, int max) => value.Length > max ? value.Substring(0, max) : value;
    }
}
