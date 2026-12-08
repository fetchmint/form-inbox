using System;
using System.Security.Cryptography;
using System.Text;

namespace FormInbox.Core
{
    /// <summary>
    /// RFC 4122 version 5 (SHA-1) identifiers. The relay and the plug-in derive the same ids
    /// from the same inputs, so retries create nothing twice.
    /// </summary>
    public static class DeterministicId
    {
        public static Guid Create(Guid @namespace, string name)
        {
            var ns = ToNetworkOrder(@namespace.ToByteArray());
            var nameBytes = Encoding.UTF8.GetBytes(name);
            var input = new byte[ns.Length + nameBytes.Length];
            Buffer.BlockCopy(ns, 0, input, 0, ns.Length);
            Buffer.BlockCopy(nameBytes, 0, input, ns.Length, nameBytes.Length);

            byte[] hash;
            using (var sha1 = SHA1.Create())
            {
                hash = sha1.ComputeHash(input);
            }

            var result = new byte[16];
            Array.Copy(hash, result, 16);
            result[6] = (byte)((result[6] & 0x0F) | 0x50);
            result[8] = (byte)((result[8] & 0x3F) | 0x80);
            return new Guid(ToNetworkOrder(result));
        }

        /// <summary>Submission id for an API post with an Idempotency-Key.</summary>
        public static Guid ForIdempotencyKey(Guid webFormId, string idempotencyKey) => Create(webFormId, "idem:" + idempotencyKey);

        /// <summary>Attachment note on the submission.</summary>
        public static Guid ForSubmissionFile(Guid submissionId, int index) => Create(submissionId, "file:" + index);

        /// <summary>Attachment note copied to the created record.</summary>
        public static Guid ForCopiedFile(Guid submissionId, int index) => Create(submissionId, "copy:" + index);

        // Guid.ToByteArray is little-endian for the first three groups; RFC 4122 uses network order.
        private static byte[] ToNetworkOrder(byte[] bytes)
        {
            var b = (byte[])bytes.Clone();
            Swap(b, 0, 3); Swap(b, 1, 2); Swap(b, 4, 5); Swap(b, 6, 7);
            return b;
        }

        private static void Swap(byte[] b, int i, int j)
        {
            var t = b[i]; b[i] = b[j]; b[j] = t;
        }
    }
}
