using System;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using W = FormInbox.Plugins.Schema.WebFormColumns;

namespace FormInbox.Plugins
{
    /// <summary>
    /// Custom API fmint_GenerateApiKey (execute privilege: write on Web form, i.e. Managers).
    /// Creates 32 random bytes, returns the key once, stores only its SHA-256 hash and an
    /// 8-character prefix. The old key stops working immediately.
    /// </summary>
    public sealed class GenerateApiKeyApi : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var ctx = new PluginContext(serviceProvider);
            var webFormId = ctx.Input<Guid>("WebFormId");

            // Proves the caller can see this web form; the write itself bypasses column security.
            ctx.User.Retrieve(Schema.WebForm, webFormId, new ColumnSet(W.Name));

            var key = NewKey();
            var update = new Entity(Schema.WebForm, webFormId);
            update[W.ApiKeyHash] = Hash(key);
            update[W.ApiKeyPrefix] = key.Substring(0, 8);
            ctx.System.Update(update);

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
