using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using FormInbox.Core;
using Microsoft.Xrm.Sdk;

namespace FormInbox.Plugins
{
    [DataContract]
    public sealed class Hello
    {
        [DataMember(Name = "fields")] public Dictionary<string, string[]> Fields { get; set; } = new Dictionary<string, string[]>();
    }

    /// <summary>Toolchain spike: proves core.dll and JSON load inside the sandbox.</summary>
    public sealed class HelloPlugin : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var hello = Json.Deserialize<Hello>("{\"fields\":{\"email\":[\"a@example.com\"]}}");
            context.OutputParameters["Result"] = Product.Name + ": " + hello.Fields["email"][0] + " as " + context.InitiatingUserId;
        }
    }
}
