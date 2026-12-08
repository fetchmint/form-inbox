using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace FormInbox.Core
{
    /// <summary>The raw submission as stored in the Submission's payload column.</summary>
    [DataContract]
    public sealed class Payload
    {
        public const int CurrentSchemaVersion = 1;

        /// <summary>Dataverse memo columns hold at most this many characters.</summary>
        public const int MaxJsonLength = 1048576;

        [DataMember(Name = "schemaVersion", Order = 0)] public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        /// <summary>Field name → values in submitted order. Repeated names (checkboxes) give several values.</summary>
        [DataMember(Name = "fields", Order = 1)] public Dictionary<string, string[]> Fields { get; set; } = new Dictionary<string, string[]>();

        [DataMember(Name = "files", Order = 2)] public List<PayloadFile> Files { get; set; } = new List<PayloadFile>();

        public static Payload Parse(string json)
        {
            var payload = Json.Deserialize<Payload>(json);
            payload.Fields = payload.Fields ?? new Dictionary<string, string[]>();
            payload.Files = payload.Files ?? new List<PayloadFile>();
            return payload;
        }

        public string ToJson() => Json.Serialize(this);

        /// <summary>All values of a field (case-insensitive name match), or none.</summary>
        public IReadOnlyList<string> Values(string? field)
        {
            if (string.IsNullOrWhiteSpace(field)) return new string[0];
            if (Fields.TryGetValue(field!, out var exact)) return exact ?? new string[0];
            var match = Fields.FirstOrDefault(f => string.Equals(f.Key, field!.Trim(), StringComparison.OrdinalIgnoreCase));
            return match.Value ?? new string[0];
        }
    }

    [DataContract]
    public sealed class PayloadFile
    {
        [DataMember(Name = "index", Order = 0)] public int Index { get; set; }
        [DataMember(Name = "field", Order = 1)] public string Field { get; set; } = "";
        [DataMember(Name = "fileName", Order = 2)] public string FileName { get; set; } = "";
        [DataMember(Name = "contentType", Order = 3)] public string ContentType { get; set; } = "";
        [DataMember(Name = "size", Order = 4)] public long Size { get; set; }
    }
}
