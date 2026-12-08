using System;
using FormInbox.Core.Engine;
using Microsoft.Xrm.Sdk;

namespace FormInbox.Plugins
{
    /// <summary>
    /// Custom API fmint_ConvertSubmission (main operation, so one transaction): claim the submission,
    /// pick the rule, create all records or none. Manual clicks pass Manual = true and run with the
    /// clicking user's rights; the async plug-in runs as the service identity.
    /// </summary>
    public sealed class ConvertSubmissionApi : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var ctx = new PluginContext(serviceProvider);
            var submissionId = ctx.Input<Guid>("SubmissionId");
            var ruleId = ctx.Input<Guid>("RuleId");
            var manual = ctx.Input<bool>("Manual");

            var converter = new SubmissionConverter(new OrgGateway(ctx.User, ctx.System), new SubmissionStore(ctx.User));
            var result = converter.Convert(submissionId, ruleId == Guid.Empty ? (Guid?)null : ruleId, manual, ctx.Execution.InitiatingUserId, DateTime.UtcNow);
            ctx.Trace($"submission {submissionId}: status {result.Status}, changed {result.Changed}");

            ctx.Execution.OutputParameters["Status"] = result.Status;
            ctx.Execution.OutputParameters["Outcome"] = result.Outcome;
        }
    }
}
