using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using FormInbox.Core.Conversion;
using FormInbox.Core.Metadata;
using FormInbox.Core.Rules;

namespace FormInbox.Core.Engine
{
    /// <summary>
    /// Checks a rule against Dataverse metadata and the role "Form Inbox – allowed tables".
    /// Used by the designer (TestRule), on save (rule plug-in) and before every conversion.
    /// </summary>
    public sealed class RuleValidator
    {
        public const string AllowedTablesRole = "Form Inbox – allowed tables";

        private static readonly Regex LogicalName = new Regex("^[a-z_][a-z0-9_]{0,99}$", RegexOptions.CultureInvariant);

        /// <summary>System and security tables a rule may never write to, plus Form Inbox's own tables.</summary>
        private static readonly HashSet<string> DeniedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "systemuser", "team", "role", "businessunit", "organization", "privilege", "roleprivileges", "systemuserroles",
            "teamroles", "teammembership", "fieldsecurityprofile", "fieldpermission", "systemuserprofiles", "teamprofiles",
            "principalobjectaccess", "solution", "solutioncomponent", "publisher", "pluginassembly", "plugintype", "pluginpackage",
            "sdkmessageprocessingstep", "sdkmessageprocessingstepimage", "customapi", "customapirequestparameter",
            "customapiresponseproperty", "workflow", "asyncoperation", "bulkdeleteoperation", "environmentvariabledefinition",
            "environmentvariablevalue", "connectionreference", "annotation", "activitymimeattachment", "appnotification",
            "savedquery", "userquery", "systemform", "sitemap", "appmodule", "webresource", "audit", "importjob",
            "fmint_webform", "fmint_submission", "fmint_rule",
        };

        private readonly IOrgGateway _gateway;
        private readonly Dictionary<string, TableInfo?> _tables = new Dictionary<string, TableInfo?>(StringComparer.OrdinalIgnoreCase);
        private IReadOnlyDictionary<string, TablePrivileges>? _allowed;

        public RuleValidator(IOrgGateway gateway)
        {
            _gateway = gateway;
        }

        public TableInfo? Table(string logicalName)
        {
            if (!LogicalName.IsMatch(logicalName ?? "")) return null;
            if (!_tables.TryGetValue(logicalName!, out var table))
            {
                table = _gateway.GetTable(logicalName!);
                _tables[logicalName!] = table;
            }
            return table;
        }

        private IReadOnlyDictionary<string, TablePrivileges> Allowed => _allowed ?? (_allowed = _gateway.GetAllowedTables());

        public List<Issue> Validate(RuleDefinition rule)
        {
            var issues = new List<Issue>();
            if (rule.SchemaVersion != RuleDefinition.CurrentSchemaVersion)
            {
                issues.Add(new Issue("schemaVersion", $"This rule uses schema version {rule.SchemaVersion}; this version of Form Inbox understands version {RuleDefinition.CurrentSchemaVersion}."));
                return issues;
            }

            ValidateConditions(rule, issues);
            if (rule.Finish != null && rule.Finish != FinishMode.Convert && rule.Finish != FinishMode.Review)
            {
                issues.Add(new Issue("finish", "Finish must be 'convert automatically' or 'send for review'."));
            }
            if (rule.Spam) return issues; // Nothing else runs.

            var createdTables = new List<TableInfo>();
            var contact = ValidateContact(rule, issues, createdTables);
            var account = ValidateAccount(rule, issues, createdTables, contact);
            var main = ValidateMain(rule, issues, createdTables);

            if (rule.Attachments)
            {
                var target = main ?? contact;
                if (target == null)
                {
                    issues.Add(new Issue("attachments", "Attachments need a main record or a contact to be copied to."));
                }
                else
                {
                    Require(target, p => p.AppendTo, "link attachments to", "Append To", "attachments", issues);
                }
            }

            ValidateOwner(rule, issues, createdTables);

            if (rule.Contact == null && rule.Account == null && rule.Main == null)
            {
                issues.Add(new Issue("", "This rule doesn't create or link anything. Add a contact or main record step, or mark as spam."));
            }
            return issues;
        }

        /// <summary>Warnings: an earlier active rule whose conditions are a subset of this rule's conditions always wins.</summary>
        public static List<Issue> HiddenBy(Guid ruleId, int order, DateTime createdOn, RuleDefinition rule, IEnumerable<RuleRow> others)
        {
            var warnings = new List<Issue>();
            var mine = new HashSet<string>(rule.Conditions.Select(Key));
            foreach (var other in others.Where(o => o.Active && o.Id != ruleId && (o.Order < order || (o.Order == order && o.CreatedOn < createdOn))))
            {
                RuleDefinition otherRule;
                try { otherRule = RuleDefinition.Parse(other.Definition); }
                catch (RuleFormatException) { continue; }
                if (otherRule.Conditions.All(c => mine.Contains(Key(c))))
                {
                    warnings.Add(new Issue("when", $"Rule '{other.Name}' comes first and matches everything this rule matches, so this rule never runs. Change the order or the conditions."));
                }
            }
            return warnings;
        }

        private static string Key(Condition c) =>
            string.Join("|", c.Type, (c.Field ?? "").Trim().ToLowerInvariant(), c.Op ?? "", (c.Value ?? "").Trim().ToLowerInvariant(),
                string.Join(",", (c.Values ?? new List<string>()).Select(v => v.Trim().ToLowerInvariant()).OrderBy(v => v)));

        private static void ValidateConditions(RuleDefinition rule, List<Issue> issues)
        {
            for (var i = 0; i < rule.Conditions.Count; i++)
            {
                var c = rule.Conditions[i];
                var path = $"when[{i}]";
                switch (c.Type)
                {
                    case ConditionType.Field:
                        if (string.IsNullOrWhiteSpace(c.Field)) issues.Add(new Issue(path, "Pick the form field this condition checks."));
                        if (c.Op == ConditionOp.EqualTo || c.Op == ConditionOp.Contains)
                        {
                            if (string.IsNullOrWhiteSpace(c.Value)) issues.Add(new Issue(path, "Enter the value to compare with."));
                        }
                        else if (c.Op == ConditionOp.IsOneOf)
                        {
                            if (c.Values == null || c.Values.All(string.IsNullOrWhiteSpace)) issues.Add(new Issue(path, "Enter at least one value."));
                        }
                        else if (c.Op != ConditionOp.Empty && c.Op != ConditionOp.NotEmpty)
                        {
                            issues.Add(new Issue(path, "Pick how the field is compared."));
                        }
                        break;
                    case ConditionType.Source:
                        if (c.Value != "direct" && c.Value != "api") issues.Add(new Issue(path, "Source must be 'website form' or 'API'."));
                        break;
                    case ConditionType.Contact:
                        if (c.Op != ConditionOp.Exists && c.Op != ConditionOp.NotExists) issues.Add(new Issue(path, "Pick 'a contact exists' or 'no contact exists'."));
                        break;
                    default:
                        issues.Add(new Issue(path, "Unknown condition type."));
                        break;
                }
            }
        }

        private TableInfo? ValidateContact(RuleDefinition rule, List<Issue> issues, List<TableInfo> created)
        {
            if (rule.Contact == null) return null;
            var step = rule.Contact;
            if (string.IsNullOrWhiteSpace(step.EmailField)) issues.Add(new Issue("contact.emailField", "Pick the form field that holds the email address."));
            if (step.AlsoMatch == AlsoMatch.Phone && string.IsNullOrWhiteSpace(step.PhoneField)) issues.Add(new Issue("contact.phoneField", "Pick the form field that holds the phone number."));
            if (step.AlsoMatch == AlsoMatch.LastName && !(step.Mappings ?? new List<Mapping>()).Any(m => m.Column == "lastname" && !string.IsNullOrWhiteSpace(m.Field)))
            {
                issues.Add(new Issue("contact.alsoMatch", "Matching on last name needs the Last Name column mapped to a form field."));
            }

            var table = Table("contact");
            if (table == null) { issues.Add(new Issue("contact", "This environment has no Contact table.")); return null; }
            if (!RequireTable(table, "contact", issues)) return table;
            Require(table, p => p.Read, "read", "Read", "contact", issues);
            Require(table, p => p.Create, "create", "Create", "contact", issues);
            created.Add(table);

            var autoColumns = new List<string> { "emailaddress1" };
            if (!string.IsNullOrWhiteSpace(step.PhoneField)) autoColumns.Add("telephone1");
            ValidateMappings(table, step.Mappings, "contact.mappings", rule, issues, autoColumns, allowContactLookup: false);
            if (rule.Account != null)
            {
                Require(table, p => p.Append, "link contacts to an account", "Append", "contact", issues);
            }
            return table;
        }

        private TableInfo? ValidateAccount(RuleDefinition rule, List<Issue> issues, List<TableInfo> created, TableInfo? contact)
        {
            if (rule.Account == null) return null;
            var step = rule.Account;
            if (!step.UseContactParent && string.IsNullOrWhiteSpace(step.NameField))
            {
                issues.Add(new Issue("account", "Pick the form field with the company name, or use the contact's account."));
            }
            if (step.UseContactParent && contact == null)
            {
                issues.Add(new Issue("account.useContactParent", "Using the contact's account needs the contact step."));
            }
            if (step.Create && string.IsNullOrWhiteSpace(step.NameField))
            {
                issues.Add(new Issue("account.create", "Creating an account needs the form field with the company name."));
            }

            var table = Table("account");
            if (table == null) { issues.Add(new Issue("account", "This environment has no Account table.")); return null; }
            if (!RequireTable(table, "account", issues)) return table;
            Require(table, p => p.Read, "read", "Read", "account", issues);
            if (step.Create)
            {
                Require(table, p => p.Create, "create", "Create", "account", issues);
                created.Add(table);
            }
            if (contact != null) Require(table, p => p.AppendTo, "link contacts to accounts", "Append To", "account", issues);
            return table;
        }

        private TableInfo? ValidateMain(RuleDefinition rule, List<Issue> issues, List<TableInfo> created)
        {
            if (rule.Main == null) return null;
            var name = (rule.Main.Table ?? "").Trim();
            if (name.Length == 0) { issues.Add(new Issue("main.table", "Pick the table for the main record.")); return null; }
            var table = Table(name);
            if (table == null) { issues.Add(new Issue("main.table", $"Table '{name}' doesn't exist in this environment.")); return null; }

            if (DeniedTables.Contains(table.LogicalName) || table.IsIntersect || !table.IsCustomizable ||
                (table.Ownership != Ownership.User && table.Ownership != Ownership.Organization))
            {
                issues.Add(new Issue("main.table", $"Form Inbox can't create {table.Plural}: it's a system or security table."));
                return null;
            }
            if (!RequireTable(table, "main.table", issues)) return table;
            Require(table, p => p.Create, "create", "Create", "main.table", issues);
            created.Add(table);
            ValidateMappings(table, rule.Main.Mappings, "main.mappings", rule, issues, new List<string>(), allowContactLookup: true);
            return table;
        }

        private void ValidateMappings(TableInfo table, List<Mapping>? mappings, string path, RuleDefinition rule, List<Issue> issues, List<string> autoColumns, bool allowContactLookup)
        {
            var list = mappings ?? new List<Mapping>();
            var seen = new HashSet<string>(autoColumns, StringComparer.OrdinalIgnoreCase);
            var usesLookup = false;

            for (var i = 0; i < list.Count; i++)
            {
                var m = list[i];
                var at = $"{path}[{i}]";
                var column = table.Column(m.Column ?? "");
                if (SystemColumns.IsHidden(table, m.Column ?? "")) { issues.Add(new Issue(at, $"Column {column?.Label ?? m.Column} is set by Dataverse and can't be filled from a form.")); continue; }
                if (column == null) { issues.Add(new Issue(at, $"{table.DisplayName} has no column '{m.Column}'.")); continue; }
                if (!seen.Add(column.LogicalName)) { issues.Add(new Issue(at, $"Column {column.Label} is filled twice.")); continue; }
                if (!column.IsValidForCreate) { issues.Add(new Issue(at, $"Column {column.Label} can't be set when a record is created.")); continue; }

                var sources = (string.IsNullOrWhiteSpace(m.Field) ? 0 : 1) + (m.Constant == null ? 0 : 1) + (string.IsNullOrWhiteSpace(m.Lookup) ? 0 : 1);
                if (sources != 1) { issues.Add(new Issue(at, $"Column {column.Label} needs exactly one of: a form field, a fixed value, or a link to the contact or account.")); continue; }

                var isLookup = column.Type == ColumnType.Lookup || column.Type == ColumnType.Customer;
                if (!string.IsNullOrWhiteSpace(m.Lookup))
                {
                    if (!isLookup) { issues.Add(new Issue(at, $"Column {column.Label} isn't a lookup, so it can't link to the {m.Lookup}.")); continue; }
                    if (m.Lookup == LookupSource.Contact && (!allowContactLookup || rule.Contact == null))
                    {
                        issues.Add(new Issue(at, allowContactLookup ? $"Column {column.Label} links to the contact, but the rule has no contact step." : $"Column {column.Label} can't link a contact to itself."));
                        continue;
                    }
                    if (m.Lookup == LookupSource.Account && rule.Account == null) { issues.Add(new Issue(at, $"Column {column.Label} links to the account, but the rule has no account step.")); continue; }
                    if (m.Lookup != LookupSource.Contact && m.Lookup != LookupSource.Account) { issues.Add(new Issue(at, "A lookup can only link to the contact or the account of this rule.")); continue; }
                    if (!column.Targets.Contains(m.Lookup!, StringComparer.OrdinalIgnoreCase))
                    {
                        issues.Add(new Issue(at, $"Column {column.Label} can't point to a {m.Lookup}; it accepts {string.Join(", ", column.Targets)}."));
                        continue;
                    }
                    usesLookup = true;
                    var target = Table(m.Lookup!);
                    if (target != null) Require(target, p => p.AppendTo, $"link {table.Plural} to {target.Plural}", "Append To", at, issues);
                    continue;
                }

                if (isLookup || column.Type == ColumnType.Owner || column.Type == ColumnType.Other)
                {
                    issues.Add(new Issue(at, isLookup
                        ? $"Column {column.Label} is a lookup; link it to the contact or account instead."
                        : $"Form Inbox can't fill column {column.Label} (type not supported)."));
                    continue;
                }

                if (m.Choices != null && m.Choices.Count > 0)
                {
                    if (column.Type != ColumnType.Choice) { issues.Add(new Issue(at, $"Column {column.Label} isn't a choice column.")); continue; }
                    foreach (var pair in m.Choices.Where(p => column.Options.All(o => o.Value != p.Value)))
                    {
                        issues.Add(new Issue(at, $"Column {column.Label} has no choice with value {pair.Value} (mapped from '{pair.Key}')."));
                    }
                }
                if (m.Invert && column.Type != ColumnType.Boolean) issues.Add(new Issue(at, $"Only Yes/No columns can be inverted; {column.Label} isn't one."));

                if (m.Constant != null)
                {
                    var converted = ValueConverter.Convert(column, new[] { m.Constant }, ValueConverter.Constant, m.Choices, m.Invert);
                    if (!converted.Ok) issues.Add(new Issue(at, converted.Error!));
                }
            }

            if (usesLookup) Require(table, p => p.Append, $"link {table.Plural} to other records", "Append", path, issues);

            foreach (var required in table.Columns.Where(c =>
                         (c.RequiredLevel == RequiredLevel.SystemRequired || c.RequiredLevel == RequiredLevel.ApplicationRequired) &&
                         c.IsValidForCreate && c.Type != ColumnType.Boolean && c.Type != ColumnType.Owner && c.Type != ColumnType.Other &&
                         !SystemColumns.IsHidden(table, c.LogicalName) && !seen.Contains(c.LogicalName)))
            {
                issues.Add(new Issue(path, $"{table.DisplayName} needs a value for {required.Label}. Add it to the mappings."));
            }
        }

        private void ValidateOwner(RuleDefinition rule, List<Issue> issues, List<TableInfo> created)
        {
            if (rule.Owner == null) return;
            if (rule.Owner.Type != "team" && rule.Owner.Type != "systemuser") { issues.Add(new Issue("owner", "The owner must be a team or a user.")); return; }
            if (!Guid.TryParse(rule.Owner.Id, out var ownerId)) { issues.Add(new Issue("owner", "Pick the team or user that owns the new records.")); return; }
            var ownerName = string.IsNullOrWhiteSpace(rule.Owner.Name) ? (rule.Owner.Type == "team" ? "The team" : "The user") : rule.Owner.Name;
            foreach (var table in created.Where(t => t.Ownership == Ownership.User).GroupBy(t => t.LogicalName).Select(g => g.First()))
            {
                Require(table, p => p.Assign, "assign", "Assign", "owner", issues);
                if (!_gateway.OwnerCanRead(rule.Owner.Type, ownerId, table.LogicalName))
                {
                    issues.Add(new Issue("owner", $"{ownerName} can't read {table.Plural}, so it can't own them. Ask your admin to give it a security role."));
                }
            }
        }

        private bool RequireTable(TableInfo table, string path, List<Issue> issues)
        {
            if (Allowed.ContainsKey(table.LogicalName)) return true;
            issues.Add(new Issue(path, $"Form Inbox isn't allowed to use {table.Plural} yet. Ask your admin to add {table.DisplayName} to the role {AllowedTablesRole}."));
            return false;
        }

        private void Require(TableInfo table, Func<TablePrivileges, bool> has, string verb, string privilege, string path, List<Issue> issues)
        {
            if (!Allowed.TryGetValue(table.LogicalName, out var privileges))
            {
                if (!issues.Any(i => i.Message.Contains(AllowedTablesRole) && i.Message.Contains(table.DisplayName)))
                {
                    issues.Add(new Issue(path, $"Form Inbox isn't allowed to use {table.Plural} yet. Ask your admin to add {table.DisplayName} to the role {AllowedTablesRole}."));
                }
                return;
            }
            if (!has(privileges))
            {
                var what = verb == "create" || verb == "read" || verb == "assign" ? $"{verb} {table.Plural}" : verb;
                issues.Add(new Issue(path, $"Form Inbox isn't allowed to {what} yet. Ask your admin to give the role {AllowedTablesRole} the {privilege} privilege on {table.DisplayName}."));
            }
        }
    }

    /// <summary>A Rule row as stored in Dataverse.</summary>
    public sealed class RuleRow
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public int Order { get; set; }
        public DateTime CreatedOn { get; set; }
        public bool Active { get; set; }
        public string? Definition { get; set; }
    }
}
