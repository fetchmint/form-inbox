using System;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Xrm.Sdk;
using W = FormInbox.Plugins.Schema.WebFormColumns;

namespace FormInbox.Plugins
{
    /// <summary>
    /// Custom API fmint_GenerateApiKey: only for people who may write the web form (Managers).
    /// Creates 32 random bytes, returns the key once, stores only its SHA-256 hash and an
    /// 8-character prefix. The old key stops working immediately.
    /// </summary>
    public sealed class GenerateApiKeyApi : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var ctx = new PluginContext(serviceProvider);
            var webFormId = ctx.Input<Guid>("WebFormId");

            var key = NewKey();

            // The prefix is written with the caller's own rights: this fails unless they may write this web form.
            var prefix = new Entity(Schema.WebForm, webFormId);
            prefix[W.ApiKeyPrefix] = key.Substring(0, 8);
            ctx.User.Update(prefix);

            // The hash column is column-secured (readable by the relay only), so it is written as SYSTEM.
            var hash = new Entity(Schema.WebForm, webFormId);
            hash[W.ApiKeyHash] = Hash(key);
            ctx.System.Update(hash);

            ctx.Execution.OutputParameters["ApiKey"] = key;
            ctx.Execution.OutputParameters["Prefix"] = key.Substring(0, 8);
        }

        public static string NewKey()
        {
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        /// <summary>Lower-case hex SHA-256 of the key's UTF-8 bytes (the relay computes the same).</summary>
        public static string Hash(string key)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                var hex = new StringBuilder(64);
                foreach (var b in hash) hex.Append(b.ToString("x2"));
                return hex.ToString();
            }
        }
    }
}
