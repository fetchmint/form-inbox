using System;
using System.Linq;
using System.ServiceModel;
using FormInbox.Core;
using FormInbox.Core.Engine;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using C = FormInbox.Plugins.Schema.SubmissionColumns;

namespace FormInbox.Plugins
{
    /// <summary>
    /// Asynchronous, on Update of the Submission status (images "pre" and "post"). Runs as the user
    /// who changed the status, so automatic conversion runs as the relay's service identity.
    /// <list type="bullet">
    /// <item>→ New: call fmint_ConvertSubmission; business errors set Failed, transient ones retry.</item>
    /// <item>→ Converted: copy the attachments to the created record (deterministic note ids).</item>
    /// <item>→ Needs attention / Failed: in-app notification to the web form's notify team.</item>
    /// <item>→ any final status: stamp "delete after".</item>
    /// </list>
    /// </summary>
    public sealed class SubmissionStatusPlugin : IPlugin
    {
        private const int ConcurrencyVersionMismatch = unchecked((int)0x80060882);
        private static readonly int[] TransientErrors =
        {
            unchecked((int)0x80072322), // number of requests exceeded the limit
            unchecked((int)0x80072321), // combined execution time exceeded the limit
            unchecked((int)0x80072326), // number of concurrent requests exceeded the limit
            unchecked((int)0x80044150), // generic SQL error
            unchecked((int)0x80044151), // SQL timeout
        };

        public void Execute(IServiceProvider serviceProvider)
        {
            var ctx = new PluginContext(serviceProvider);
            if (ctx.Execution.Depth > 4) return;

            var pre = Image(ctx.Execution.PreEntityImages, "pre");
            var post = Image(ctx.Execution.PostEntityImages, "post");
            if (post == null) return;
            var before = pre?.GetAttributeValue<OptionSetValue>(C.Status)?.Value;
            var after = post.GetAttributeValue<OptionSetValue>(C.Status)?.Value;
            if (after == null || before == after) return;

            switch (after.Value)
            {
                case SubmissionStatus.New:
                    Convert(ctx, post.Id);
                    return; // The status change that conversion makes triggers this plug-in again.
                case SubmissionStatus.Converted:
                    Attachments.Copy(ctx.User, post.Id, ctx.Trace);
                    break;
                case SubmissionStatus.NeedsAttention:
                case SubmissionStatus.Failed:
                    Notifications.Send(ctx.User, post, after.Value);
                    break;
            }

            if (SubmissionStatus.IsFinal(after.Value))
            {
                var stamp = new Entity(Schema.Submission, post.Id);
                stamp[C.DeleteAfter] = DateTime.UtcNow.Date.AddDays(Retention.DaysFor(after.Value));
                ctx.User.Update(stamp);
            }
        }

        private static void Convert(PluginContext ctx, Guid submissionId)
        {
            try
            {
                var request = new OrganizationRequest("fmint_ConvertSubmission");
                request["SubmissionId"] = submissionId;
                ctx.User.Execute(request);
            }
            catch (FaultException<OrganizationServiceFault> ex) when (ex.Detail.ErrorCode == ConcurrencyVersionMismatch)
            {
                ctx.Trace("lost the claim; someone else is converting this submission");
            }
            catch (FaultException<OrganizationServiceFault> ex) when (TransientErrors.Contains(ex.Detail.ErrorCode))
            {
                throw new InvalidPluginExecutionException(OperationStatus.Retry, "Dataverse is busy; the conversion will be retried.");
            }
            catch (FaultException<OrganizationServiceFault> ex)
            {
                // ConvertSubmission rolled back: no records exist. Say why in plain language.
                ctx.Trace($"conversion failed with 0x{ex.Detail.ErrorCode:x8}");
                new SubmissionStore(ctx.User).MarkFailed(submissionId, "Dataverse refused the records: " + ex.Detail.Message);
            }
        }

        private static Entity? Image(EntityImageCollection images, string name) => images.Contains(name) ? images[name] : null;
    }

    internal static class Attachments
    {
        public static void Copy(IOrganizationService service, Guid submissionId, Action<string> trace)
        {
            var row = service.Retrieve(Schema.Submission, submissionId, new ColumnSet(C.CreatedRecords, C.Payload));
            var recordsJson = row.GetAttributeValue<string>(C.CreatedRecords);
            if (string.IsNullOrWhiteSpace(recordsJson)) return;
            var target = Json.Deserialize<System.Collections.Generic.List<CreatedRecord>>(recordsJson).FirstOrDefault(r => r.Attachments);
            if (target == null) return;

            var payload = Payload.Parse(row.GetAttributeValue<string>(C.Payload) ?? "{}");
            var failed = new System.Collections.Generic.List<string>();
            foreach (var file in payload.Files)
            {
                var copyId = DeterministicId.ForCopiedFile(submissionId, file.Index);
                try
                {
                    if (Exists(service, copyId)) continue;
                    var source = service.Retrieve("annotation", DeterministicId.ForSubmissionFile(submissionId, file.Index),
                        new ColumnSet("subject", "notetext", "filename", "mimetype", "documentbody"));
                    var copy = new Entity("annotation", copyId);
                    foreach (var column in new[] { "subject", "notetext", "filename", "mimetype", "documentbody" })
                    {
                        if (source.Contains(column)) copy[column] = source[column];
                    }
                    copy["objectid"] = new EntityReference(target.Table, Guid.Parse(target.Id));
                    service.Create(copy);
                }
                catch (FaultException<OrganizationServiceFault> ex)
                {
                    trace($"attachment {file.Index} not copied: 0x{ex.Detail.ErrorCode:x8}");
                    failed.Add(file.FileName);
                }
            }

            if (failed.Count > 0)
            {
                // Make it visible on the submission instead of only in a failed system job.
                var outcome = service.Retrieve(Schema.Submission, submissionId, new ColumnSet(C.Outcome)).GetAttributeValue<string>(C.Outcome) ?? "";
                var update = new Entity(Schema.Submission, submissionId);
                update[C.Outcome] = SubmissionStore.Truncate($"{outcome} {failed.Count} attachment(s) couldn't be copied to the record: {string.Join(", ", failed)}.".Trim(), Schema.OutcomeMaxLength);
                service.Update(update);
            }
        }

        private static bool Exists(IOrganizationService service, Guid annotationId)
        {
            var query = new QueryExpression("annotation") { ColumnSet = new ColumnSet(false), TopCount = 1 };
            query.Criteria.AddCondition("annotationid", ConditionOperator.Equal, annotationId);
            return service.RetrieveMultiple(query).Entities.Count > 0;
        }
    }

    internal static class Notifications
    {
        private const int IconFailure = 100000002;
        private const int IconWarning = 100000003;
        private const int ToastTimed = 200000000;

        public static void Send(IOrganizationService service, Entity submission, int status)
        {
            var webForm = submission.GetAttributeValue<EntityReference>(C.WebForm);
            if (webForm == null) return;
            var team = service.Retrieve(Schema.WebForm, webForm.Id, new ColumnSet(Schema.WebFormColumns.NotifyTeam))
                .GetAttributeValue<EntityReference>(Schema.WebFormColumns.NotifyTeam);
            if (team == null) return;

            var members = new QueryExpression("systemuser") { ColumnSet = new ColumnSet(false) };
            members.Criteria.AddCondition("isdisabled", ConditionOperator.Equal, false);
            members.AddLink("teammembership", "systemuserid", "systemuserid").LinkCriteria.AddCondition("teamid", ConditionOperator.Equal, team.Id);

            var outcome = service.Retrieve(Schema.Submission, submission.Id, new ColumnSet(C.Outcome, C.Name));
            var title = status == SubmissionStatus.Failed ? "Submission failed" : "Submission needs attention";
            var body = SubmissionStore.Truncate($"{outcome.GetAttributeValue<string>(C.Name)}: {outcome.GetAttributeValue<string>(C.Outcome)}", 1000);
            var data = "{\"actions\":[{\"title\":\"Open submission\",\"data\":{\"url\":\"?pagetype=entityrecord&etn=fmint_submission&id=" + submission.Id + "\"}}]}";

            foreach (var member in service.RetrieveMultiple(members).Entities)
            {
                var notification = new Entity("appnotification");
                notification["title"] = title;
                notification["body"] = body;
                notification["ownerid"] = new EntityReference("systemuser", member.Id);
                notification["icontype"] = new OptionSetValue(status == SubmissionStatus.Failed ? IconFailure : IconWarning);
                notification["toasttype"] = new OptionSetValue(ToastTimed);
                notification["data"] = data;
                service.Create(notification);
            }
        }
    }
}
