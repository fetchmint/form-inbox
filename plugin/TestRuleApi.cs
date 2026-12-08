using System;
using System.Collections.Generic;
using System.Linq;
using FormInbox.Core;
using FormInbox.Core.Engine;
using FormInbox.Core.Rules;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace FormInbox.Plugins
{
    /// <summary>
    /// Custom API fmint_TestRule: validates a rule (saved or draft) and, given a submission, shows
    /// what it would match and create. A dry run: it never writes. Reads use the caller's rights.
    /// </summary>
    public sealed class TestRuleApi : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var ctx = new PluginContext(serviceProvider);
            ctx.Execution.OutputParameters["Result"] = Json.Serialize(Run(ctx));
        }

        private static TestRuleResult Run(PluginContext ctx)
        {
            var result = new TestRuleResult();
            var ruleId = ctx.Input<Guid>("RuleId");
            var draft = ctx.Input<string>("Definition");
            var webFormId = ctx.Input<Guid>("WebFormId");
            var submissionId = ctx.Input<Guid>("SubmissionId");

            var row = new RuleRow { Id = ruleId, Name = "This rule", Order = int.MaxValue, Active = true, CreatedOn = DateTime.UtcNow, Definition = draft };
            if (ruleId != Guid.Empty)
            {
                var saved = SubmissionStore.ToRule(ctx.User.Retrieve(Schema.Rule, ruleId,
                    new ColumnSet(Schema.RuleColumns.Name, Schema.RuleColumns.Order, Schema.RuleColumns.Definition, Schema.RuleColumns.WebForm, "createdon")));
                row.Name = saved.Name;
                row.Order = saved.Order;
                row.CreatedOn = saved.CreatedOn;
                if (string.IsNullOrWhiteSpace(draft)) row.Definition = saved.Definition;
                if (webFormId == Guid.Empty)
                {
                    webFormId = ctx.User.Retrieve(Schema.Rule, ruleId, new ColumnSet(Schema.RuleColumns.WebForm))
                        .GetAttributeValue<EntityReference>(Schema.RuleColumns.WebForm)?.Id ?? Guid.Empty;
                }
            }

            RuleDefinition rule;
            try
            {
                rule = RuleDefinition.Parse(row.Definition);
            }
            catch (RuleFormatException ex)
            {
                result.Errors.Add(new Issue("", ex.Message));
                return result;
            }

            var gateway = new OrgGateway(ctx.User, ctx.System);
            var planner = new Planner(gateway);
            result.Errors = planner.Validator.Validate(rule);
            result.Valid = result.Errors.Count == 0;

            var store = new SubmissionStore(ctx.User);
            if (webFormId != Guid.Empty)
            {
                result.Warnings = RuleValidator.HiddenBy(row.Id, row.Order, row.CreatedOn, rule, store.LoadRules(webFormId));
            }

            if (submissionId == Guid.Empty) return result;

            var submission = store.Load(submissionId)!;
            var evaluation = planner.Evaluate(new SubmissionInput
            {
                Id = submission.Id,
                Payload = Payload.Parse(string.IsNullOrWhiteSpace(submission.PayloadJson) ? "{}" : submission.PayloadJson!),
                Source = SubmissionSource.Name(submission.Source),
                Locale = submission.Locale,
            }, new[] { row });

            result.Matched = evaluation.Trace.Rules.Any(r => r.Matched);
            result.Trace = evaluation.Trace;
            result.Status = evaluation.Status;
            result.Outcome = result.Matched ? evaluation.Outcome : "This rule doesn't match the submission.";
            if (evaluation.Plan != null)
            {
                result.Records = evaluation.Plan.Records.Select(r => new RecordPreview
                {
                    Table = r.Table,
                    TableLabel = r.TableLabel,
                    Action = r.IsNew ? "create" : "link",
                    Label = r.Label,
                    Id = r.ExistingId?.ToString(),
                    Values = r.Values.Select(v => new ValuePreview { Column = v.Column, Label = v.Label, Value = v.Display }).ToList(),
                }).ToList();
            }
            return result;
        }
    }
}
