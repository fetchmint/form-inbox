using System;
using System.Collections.Generic;
using System.Linq;

namespace FormInbox.Core.Engine
{
    /// <summary>What ConvertSubmission needs from the Submission and Rule tables.</summary>
    public interface ISubmissionStore
    {
        StoredSubmission? Load(Guid submissionId);

        /// <summary>Sets status Converting only if the row hasn't changed since <see cref="Load"/> (row-version check). Throws when it lost the race.</summary>
        void Claim(StoredSubmission submission);

        IReadOnlyList<RuleRow> LoadRules(Guid webFormId);

        void Complete(Guid submissionId, ConversionResult result);
    }

    public sealed class StoredSubmission
    {
        public Guid Id { get; set; }
        public int Status { get; set; }
        public string? RowVersion { get; set; }
        public string? Outcome { get; set; }
        public Guid WebFormId { get; set; }
        public string? Locale { get; set; }
        public int Source { get; set; }
        public string? PayloadJson { get; set; }
    }

    public sealed class ConversionResult
    {
        public int Status { get; set; }
        public string Outcome { get; set; } = "";
        public Guid? RuleId { get; set; }
        public Guid? ContactId { get; set; }
        public string? SenderEmail { get; set; }
        public Trace? Trace { get; set; }
        public List<CreatedRecord> Records { get; set; } = new List<CreatedRecord>();
        public Guid? ConvertedBy { get; set; }
        public DateTime? ConvertedOn { get; set; }
        /// <summary>False when the submission wasn't claimable and nothing changed.</summary>
        public bool Changed { get; set; }
    }

    /// <summary>
    /// ConvertSubmission: claim, decide, write. Everything here runs in one Dataverse transaction
    /// (the Custom API's main operation), so either all records exist afterwards or none.
    /// Attachments are copied later, outside the transaction.
    /// </summary>
    public sealed class SubmissionConverter
    {
        private readonly IOrgGateway _gateway;
        private readonly ISubmissionStore _store;

        public SubmissionConverter(IOrgGateway gateway, ISubmissionStore store)
        {
            _gateway = gateway;
            _store = store;
        }

        public ConversionResult Convert(Guid submissionId, Guid? ruleId, bool manual, Guid userId, DateTime nowUtc)
        {
            var submission = _store.Load(submissionId) ?? throw new InvalidOperationException("The submission doesn't exist.");
            if (!SubmissionStatus.IsClaimable(submission.Status))
            {
                // A second click or a retry: report the current outcome, change nothing.
                return new ConversionResult { Status = submission.Status, Outcome = submission.Outcome ?? SubmissionStatus.Label(submission.Status), Changed = false };
            }

            _store.Claim(submission);

            var input = new SubmissionInput
            {
                Id = submission.Id,
                Payload = Payload.Parse(string.IsNullOrWhiteSpace(submission.PayloadJson) ? "{}" : submission.PayloadJson!),
                Source = SubmissionSource.Name(submission.Source),
                Locale = submission.Locale,
            };
            var evaluation = new Planner(_gateway).Evaluate(input, _store.LoadRules(submission.WebFormId), ruleId, manual);

            var result = new ConversionResult
            {
                Status = evaluation.Status,
                Outcome = evaluation.Outcome,
                RuleId = evaluation.RuleId,
                SenderEmail = evaluation.SenderEmail,
                Trace = evaluation.Trace,
                Changed = true,
            };

            if (evaluation.Converts)
            {
                result.Records = PlanExecutor.Execute(evaluation.Plan!, _gateway);
                var target = PlanExecutor.AttachmentTarget(evaluation.Plan!, result.Records);
                if (target != null) target.Attachments = true;
                result.Outcome = Describe.Plan(evaluation.Plan!, done: true);
                result.ConvertedBy = userId;
                result.ConvertedOn = nowUtc;
            }

            var contact = result.Records.FirstOrDefault(r => r.Table == "contact");
            if (contact != null) result.ContactId = Guid.Parse(contact.Id);
            else if (evaluation.Plan?.Contact?.ExistingId != null) result.ContactId = evaluation.Plan.Contact.ExistingId;

            _store.Complete(submission.Id, result);
            return result;
        }
    }
}
