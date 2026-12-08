using System;
using Microsoft.Xrm.Sdk;

namespace FormInbox.Plugins
{
    /// <summary>The services a Form Inbox plug-in needs, resolved once.</summary>
    public sealed class PluginContext
    {
        public PluginContext(IServiceProvider serviceProvider)
        {
            Execution = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            Tracing = (ITracingService)serviceProvider.GetService(typeof(ITracingService));
            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));
            // The caller's own rights: all data reads and writes.
            User = factory.CreateOrganizationService(Execution.UserId);
            // SYSTEM: only for reading security metadata (role privileges) and the protected key hash.
            System = factory.CreateOrganizationService(null);
        }

        public IPluginExecutionContext Execution { get; }
        public ITracingService Tracing { get; }
        public IOrganizationService User { get; }
        public IOrganizationService System { get; }

        public T Input<T>(string name, T fallback = default!) =>
            Execution.InputParameters.Contains(name) && Execution.InputParameters[name] is T value ? value : fallback;

        public void Trace(string message) => Tracing?.Trace(message);
    }
}
