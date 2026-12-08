using System;
using System.Collections.Generic;
using System.Linq;
using FormInbox.Core;
using FormInbox.Core.Engine;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using C = FormInbox.Plugins.Schema.SubmissionColumns;
using R = FormInbox.Plugins.Schema.RuleColumns;

namespace FormInbox.Plugins
{
    /// <summary>Submissions and rules in Dataverse, read and written with the caller's rights.</summary>
    public sealed class SubmissionStore : ISubmissionStore
    {
        private readonly IOrganizationService _service;

        public SubmissionStore(IOrganizationService service)
        {
            _service = service;
        }

        public StoredSubmission? Load(Guid submissionId)
        {
            var row = _service.Retrieve(Schema.Submission, submissionId, new ColumnSet(C.Status, C.Outcome, C.WebForm, C.Source, C.Payload));
            var webForm = row.GetAttributeValue<EntityReference>(C.WebForm);
            string? locale = null;
            if (webForm != null)
            {
                locale = _service.Retrieve(Schema.WebForm, webForm.Id, new ColumnSet(Schema.WebFormColumns.Locale)).GetAttributeValue<string>(Schema.WebFormColumns.Locale);
            }
            return new StoredSubmission
            {
                Id = row.Id,
                Status = row.GetAttributeValue<OptionSetValue>(C.Status)?.Value ?? SubmissionStatus.Receiving,
                RowVersion = row.RowVersion,
                Outcome = row.GetAttributeValue<string>(C.Outcome),
                WebFormId = webForm?.Id ?? Guid.Empty,
                Locale = locale,
                Source = row.GetAttributeValue<OptionSetValue>(C.Source)?.Value ?? SubmissionSource.Direct,
                PayloadJson = row.GetAttributeValue<string>(C.Payload),
            };
        }

        public void Claim(StoredSubmission submission)
        {
            var claim = new Entity(Schema.Submission, submission.Id) { RowVersion = submission.RowVersion };
            claim[C.Status] = new OptionSetValue(SubmissionStatus.Converting);
            // Fails with ConcurrencyVersionMismatch when someone else changed the row since Load.
            _service.Execute(new UpdateRequest { Target = claim, ConcurrencyBehavior = ConcurrencyBehavior.IfRowVersionMatches });
        }

        public IReadOnlyList<RuleRow> LoadRules(Guid webFormId)
        {
            var query = new QueryExpression(Schema.Rule) { ColumnSet = new ColumnSet(R.Name, R.Order, R.Active, R.Definition, "createdon") };
            query.Criteria.AddCondition(R.WebForm, ConditionOperator.Equal, webFormId);
            query.Criteria.AddCondition("statecode", ConditionOperator.Equal, 0);
            return _service.RetrieveMultiple(query).Entities.Select(ToRule).ToList();
        }

        public static RuleRow ToRule(Entity e) => new RuleRow
        {
            Id = e.Id,
            Name = e.GetAttributeValue<string>(R.Name) ?? "",
            Order = e.GetAttributeValue<int?>(R.Order) ?? 0,
            Active = e.GetAttributeValue<bool>(R.Active),
            Definition = e.GetAttributeValue<string>(R.Definition),
            CreatedOn = e.GetAttributeValue<DateTime?>("createdon") ?? DateTime.MinValue,
        };

        public void Complete(Guid submissionId, ConversionResult result)
        {
            var update = new Entity(Schema.Submission, submissionId);
            update[C.Status] = new OptionSetValue(result.Status);
            update[C.Outcome] = Truncate(result.Outcome, Schema.OutcomeMaxLength);
            update[C.Trace] = result.Trace == null ? null : Json.Serialize(result.Trace);
            update[C.Rule] = result.RuleId.HasValue ? new EntityReference(Schema.Rule, result.RuleId.Value) : null;
            if (result.ContactId.HasValue) update[C.Contact] = new EntityReference("contact", result.ContactId.Value);
            if (result.SenderEmail != null) update[C.SenderEmail] = result.SenderEmail;
            if (result.Records.Count > 0) update[C.CreatedRecords] = Json.Serialize(result.Records);
            if (result.ConvertedBy.HasValue) update[C.ConvertedBy] = new EntityReference("systemuser", result.ConvertedBy.Value);
            if (result.ConvertedOn.HasValue) update[C.ConvertedOn] = result.ConvertedOn.Value;
            _service.Update(update);
        }

        /// <summary>Marks a submission Failed after ConvertSubmission rolled back.</summary>
        public void MarkFailed(Guid submissionId, string reason)
        {
            // Only when it's still New: someone may have converted or handled it in the meantime.
            var current = _service.Retrieve(Schema.Submission, submissionId, new ColumnSet(C.Status)).GetAttributeValue<OptionSetValue>(C.Status)?.Value;
            if (current != SubmissionStatus.New) return;
            var update = new Entity(Schema.Submission, submissionId);
            update[C.Status] = new OptionSetValue(SubmissionStatus.Failed);
            update[C.Outcome] = Truncate(reason, Schema.OutcomeMaxLength);
            _service.Update(update);
        }

        public static string Truncate(string value, int max) => value.Length > max ? value.Substring(0, max - 1) + "…" : value;
    }
}
