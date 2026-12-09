using System.Collections.Generic;
using System.Runtime.Serialization;

namespace FormInbox.Core.Engine
{
    /// <summary>Why a rule matched or not, and what each step decided. Stored on the Submission.</summary>
    [DataContract]
    public sealed class Trace
    {
        [DataMember(Name = "rules", Order = 0)] public List<RuleTrace> Rules { get; set; } = new List<RuleTrace>();
        [DataMember(Name = "steps", Order = 1)] public List<string> Steps { get; set; } = new List<string>();
    }

    [DataContract]
    public sealed class RuleTrace
    {
        [DataMember(Name = "ruleId", Order = 0)] public string RuleId { get; set; } = "";
        [DataMember(Name = "name", Order = 1)] public string Name { get; set; } = "";
        [DataMember(Name = "matched", Order = 2)] public bool Matched { get; set; }
        [DataMember(Name = "conditions", Order = 3)] public List<ConditionTrace> Conditions { get; set; } = new List<ConditionTrace>();
    }

    [DataContract]
    public sealed class ConditionTrace
    {
        [DataMember(Name = "text", Order = 0)] public string Text { get; set; } = "";
        [DataMember(Name = "result", Order = 1)] public bool Result { get; set; }
    }

    /// <summary>A rule problem in key-user language. <see cref="Path"/> points into the definition, e.g. <c>main.mappings[0]</c>.</summary>
    [DataContract]
    public sealed class Issue
    {
        public Issue() { }
        public Issue(string path, string message) { Path = path; Message = message; }
        [DataMember(Name = "path", Order = 0)] public string Path { get; set; } = "";
        [DataMember(Name = "message", Order = 1)] public string Message { get; set; } = "";
    }

    /// <summary>A record the conversion created or linked; stored as JSON on the Submission.</summary>
    [DataContract]
    public sealed class CreatedRecord
    {
        [DataMember(Name = "table", Order = 0)] public string Table { get; set; } = "";
        [DataMember(Name = "id", Order = 1)] public string Id { get; set; } = "";
        [DataMember(Name = "label", Order = 2)] public string Label { get; set; } = "";
        /// <summary>The table's English display name, or its original label in quotes (see <see cref="Metadata.TableInfo.EnglishLabels"/>).</summary>
        [DataMember(Name = "tableLabel", Order = 5, EmitDefaultValue = false)] public string? TableLabel { get; set; }
        /// <summary><c>created</c> or <c>linked</c>.</summary>
        [DataMember(Name = "action", Order = 3)] public string Action { get; set; } = "";
        /// <summary>True on the record that receives copies of the attachments.</summary>
        [DataMember(Name = "attachments", Order = 4, EmitDefaultValue = false)] public bool Attachments { get; set; }
    }

    /// <summary>Response of the TestRule Custom API.</summary>
    [DataContract]
    public sealed class TestRuleResult
    {
        [DataMember(Name = "valid", Order = 0)] public bool Valid { get; set; }
        [DataMember(Name = "errors", Order = 1)] public List<Issue> Errors { get; set; } = new List<Issue>();
        [DataMember(Name = "warnings", Order = 2)] public List<Issue> Warnings { get; set; } = new List<Issue>();
        [DataMember(Name = "matched", Order = 3)] public bool Matched { get; set; }
        [DataMember(Name = "trace", Order = 4, EmitDefaultValue = false)] public Trace? Trace { get; set; }
        [DataMember(Name = "outcome", Order = 5, EmitDefaultValue = false)] public string? Outcome { get; set; }
        [DataMember(Name = "status", Order = 6, EmitDefaultValue = false)] public int? Status { get; set; }
        [DataMember(Name = "records", Order = 7)] public List<RecordPreview> Records { get; set; } = new List<RecordPreview>();
    }

    [DataContract]
    public sealed class RecordPreview
    {
        [DataMember(Name = "table", Order = 0)] public string Table { get; set; } = "";
        [DataMember(Name = "tableLabel", Order = 1)] public string TableLabel { get; set; } = "";
        /// <summary><c>create</c> or <c>link</c>.</summary>
        [DataMember(Name = "action", Order = 2)] public string Action { get; set; } = "";
        [DataMember(Name = "label", Order = 3)] public string Label { get; set; } = "";
        [DataMember(Name = "id", Order = 4)] public string? Id { get; set; }
        [DataMember(Name = "values", Order = 5)] public List<ValuePreview> Values { get; set; } = new List<ValuePreview>();
    }

    [DataContract]
    public sealed class ValuePreview
    {
        [DataMember(Name = "column", Order = 0)] public string Column { get; set; } = "";
        [DataMember(Name = "label", Order = 1)] public string Label { get; set; } = "";
        [DataMember(Name = "value", Order = 2)] public string Value { get; set; } = "";
    }
}
