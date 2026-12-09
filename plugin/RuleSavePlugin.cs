using System;
using System.Linq;
using FormInbox.Core.Engine;
using FormInbox.Core.Rules;
using Microsoft.Xrm.Sdk;
using R = FormInbox.Plugins.Schema.RuleColumns;

namespace FormInbox.Plugins
{
    /// <summary>
    /// Synchronous pre-operation on Create and Update of a Rule (pre-image "pre"): writes the summary
    /// text and refuses to switch on a rule with errors.
    /// </summary>
    public sealed class RuleSavePlugin : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var ctx = new PluginContext(serviceProvider);
            if (!(ctx.Execution.InputParameters["Target"] is Entity target)) return;
            var pre = ctx.Execution.PreEntityImages.Contains("pre") ? ctx.Execution.PreEntityImages["pre"] : null;

            var definition = Value<string>(target, pre, R.Definition);
            var active = Value<bool>(target, pre, R.Active);

            RuleDefinition rule;
            try
            {
                rule = RuleDefinition.Parse(definition);
            }
            catch (RuleFormatException ex)
            {
                if (active) throw new InvalidPluginExecutionException("This rule can't be switched on yet: " + ex.Message);
                target[R.Summary] = "Not finished yet.";
                return;
            }

            var gateway = new OrgGateway(ctx.User, ctx.System);
            var main = rule.Main == null ? null : gateway.GetTable(rule.Main.Table);
            target[R.Summary] = Describe.Rule(rule, main?.DisplayName, main?.EnglishLabels ?? true);

            if (!active) return;
            var errors = new RuleValidator(gateway).Validate(rule);
            if (errors.Count > 0)
            {
                throw new InvalidPluginExecutionException("This rule can't be switched on yet:" + Environment.NewLine +
                    string.Join(Environment.NewLine, errors.Select(e => "• " + e.Message)));
            }
        }

        private static T Value<T>(Entity target, Entity? pre, string column) =>
            target.Contains(column) ? target.GetAttributeValue<T>(column) : pre != null ? pre.GetAttributeValue<T>(column) : default!;
    }
}
