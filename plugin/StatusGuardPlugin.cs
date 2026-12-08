using System;
using FormInbox.Core;
using Microsoft.Xrm.Sdk;
using C = FormInbox.Plugins.Schema.SubmissionColumns;

namespace FormInbox.Plugins
{
    /// <summary>
    /// Synchronous pre-operation on Update of the Submission status (pre-image "pre"). Enforces
    /// <see cref="SubmissionStatus.CanChange"/> against the row as stored, not as a (possibly stale)
    /// form saw it: nothing leaves Converted, and only ConvertSubmission claims and finishes conversions.
    /// </summary>
    public sealed class StatusGuardPlugin : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var ctx = new PluginContext(serviceProvider);
            if (!(ctx.Execution.InputParameters["Target"] is Entity target) || !target.Contains(C.Status)) return;
            var pre = ctx.Execution.PreEntityImages.Contains("pre") ? ctx.Execution.PreEntityImages["pre"] : null;
            var from = pre?.GetAttributeValue<OptionSetValue>(C.Status)?.Value ?? SubmissionStatus.Receiving;
            var to = target.GetAttributeValue<OptionSetValue>(C.Status)?.Value ?? SubmissionStatus.Receiving;

            if (!SubmissionStatus.CanChange(from, to, ByConverter(ctx.Execution)))
            {
                throw new InvalidPluginExecutionException(
                    $"This submission is {SubmissionStatus.Label(from)} and can't be set to {SubmissionStatus.Label(to)}. Refresh the page to see its current state.");
            }
        }

        private static bool ByConverter(IPluginExecutionContext context)
        {
            for (var c = context; c != null; c = c.ParentContext)
            {
                if (c.MessageName == "fmint_ConvertSubmission") return true;
            }
            return false;
        }
    }
}
