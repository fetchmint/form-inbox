using System.Collections.Generic;
using System.Runtime.Serialization;

namespace FormInbox.Core.Rules
{
    /// <summary>
    /// A rule: all conditions in <see cref="When"/> must hold; then the steps run in a fixed order
    /// (spam, contact, account, main record, attachments, owner, finish). Every step is optional.
    /// </summary>
    [DataContract]
    public sealed class RuleDefinition
    {
        public const int CurrentSchemaVersion = 1;

        [DataMember(Name = "schemaVersion", Order = 0)] public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        [DataMember(Name = "when", Order = 1, EmitDefaultValue = false)] public List<Condition>? When { get; set; }
        [DataMember(Name = "spam", Order = 2, EmitDefaultValue = false)] public bool Spam { get; set; }
        [DataMember(Name = "contact", Order = 3, EmitDefaultValue = false)] public ContactStep? Contact { get; set; }
        [DataMember(Name = "account", Order = 4, EmitDefaultValue = false)] public AccountStep? Account { get; set; }
        [DataMember(Name = "main", Order = 5, EmitDefaultValue = false)] public MainStep? Main { get; set; }
        [DataMember(Name = "attachments", Order = 6, EmitDefaultValue = false)] public bool Attachments { get; set; }
        [DataMember(Name = "owner", Order = 7, EmitDefaultValue = false)] public OwnerStep? Owner { get; set; }
        [DataMember(Name = "finish", Order = 8, EmitDefaultValue = false)] public string? Finish { get; set; }

        public IReadOnlyList<Condition> Conditions => When ?? new List<Condition>();
        public bool AutoConvert => Finish == null || Finish == FinishMode.Convert;

        public static RuleDefinition Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new RuleFormatException("The rule has no definition yet.");
            try
            {
                return Json.Deserialize<RuleDefinition>(json!) ?? throw new RuleFormatException("The rule definition is empty.");
            }
            catch (SerializationException)
            {
                throw new RuleFormatException("The rule definition isn't valid JSON for schema version 1.");
            }
        }

        public string ToJson() => Json.Serialize(this);
    }

    public static class FinishMode
    {
        public const string Convert = "convert";
        public const string Review = "review";
    }

    [DataContract]
    public sealed class Condition
    {
        /// <summary><c>field</c>, <c>source</c> or <c>contact</c>.</summary>
        [DataMember(Name = "type", Order = 0)] public string Type { get; set; } = ConditionType.Field;
        [DataMember(Name = "field", Order = 1, EmitDefaultValue = false)] public string? Field { get; set; }
        /// <summary>field: empty, notEmpty, equals, contains, isOneOf. contact: exists, notExists.</summary>
        [DataMember(Name = "op", Order = 2, EmitDefaultValue = false)] public string? Op { get; set; }
        [DataMember(Name = "value", Order = 3, EmitDefaultValue = false)] public string? Value { get; set; }
        [DataMember(Name = "values", Order = 4, EmitDefaultValue = false)] public List<string>? Values { get; set; }
    }

    public static class ConditionType
    {
        public const string Field = "field";
        public const string Source = "source";
        public const string Contact = "contact";
    }

    public static class ConditionOp
    {
        public const string Empty = "empty";
        public const string NotEmpty = "notEmpty";
        public const string EqualTo = "equals";
        public const string Contains = "contains";
        public const string IsOneOf = "isOneOf";
        public const string Exists = "exists";
        public const string NotExists = "notExists";
    }

    [DataContract]
    public sealed class ContactStep
    {
        [DataMember(Name = "emailField", Order = 0)] public string EmailField { get; set; } = "email";
        /// <summary><c>none</c>, <c>phone</c> or <c>lastName</c>.</summary>
        [DataMember(Name = "alsoMatch", Order = 1, EmitDefaultValue = false)] public string? AlsoMatch { get; set; }
        [DataMember(Name = "phoneField", Order = 2, EmitDefaultValue = false)] public string? PhoneField { get; set; }
        [DataMember(Name = "mappings", Order = 3, EmitDefaultValue = false)] public List<Mapping>? Mappings { get; set; }
    }

    public static class AlsoMatch
    {
        public const string None = "none";
        public const string Phone = "phone";
        public const string LastName = "lastName";
    }

    [DataContract]
    public sealed class AccountStep
    {
        [DataMember(Name = "useContactParent", Order = 0, EmitDefaultValue = false)] public bool UseContactParent { get; set; }
        [DataMember(Name = "nameField", Order = 1, EmitDefaultValue = false)] public string? NameField { get; set; }
        [DataMember(Name = "create", Order = 2, EmitDefaultValue = false)] public bool Create { get; set; }
    }

    [DataContract]
    public sealed class MainStep
    {
        [DataMember(Name = "table", Order = 0)] public string Table { get; set; } = "";
        [DataMember(Name = "mappings", Order = 1, EmitDefaultValue = false)] public List<Mapping>? Mappings { get; set; }
    }

    /// <summary>One column: exactly one of field, constant or lookup.</summary>
    [DataContract]
    public sealed class Mapping
    {
        [DataMember(Name = "column", Order = 0)] public string Column { get; set; } = "";
        [DataMember(Name = "field", Order = 1, EmitDefaultValue = false)] public string? Field { get; set; }
        [DataMember(Name = "constant", Order = 2, EmitDefaultValue = false)] public string? Constant { get; set; }
        /// <summary><c>contact</c> or <c>account</c>: the record from step 2 or 3.</summary>
        [DataMember(Name = "lookup", Order = 3, EmitDefaultValue = false)] public string? Lookup { get; set; }
        /// <summary>Choice columns: submitted text → option value.</summary>
        [DataMember(Name = "choices", Order = 4, EmitDefaultValue = false)] public Dictionary<string, int>? Choices { get; set; }
        /// <summary>Yes/No columns: store the opposite (e.g. a newsletter tick into "Do not allow bulk email").</summary>
        [DataMember(Name = "invert", Order = 5, EmitDefaultValue = false)] public bool Invert { get; set; }
    }

    public static class LookupSource
    {
        public const string Contact = "contact";
        public const string Account = "account";
    }

    [DataContract]
    public sealed class OwnerStep
    {
        /// <summary><c>team</c> or <c>systemuser</c>.</summary>
        [DataMember(Name = "type", Order = 0)] public string Type { get; set; } = "team";
        [DataMember(Name = "id", Order = 1)] public string Id { get; set; } = "";
        [DataMember(Name = "name", Order = 2, EmitDefaultValue = false)] public string? Name { get; set; }
    }

    public sealed class RuleFormatException : System.Exception
    {
        public RuleFormatException(string message) : base(message) { }
    }
}
