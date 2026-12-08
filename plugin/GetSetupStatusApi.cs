using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using FormInbox.Core;
using FormInbox.Core.Engine;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using C = FormInbox.Plugins.Schema.SubmissionColumns;

namespace FormInbox.Plugins
{
    /// <summary>
    /// Custom API fmint_GetSetupStatus: what the Setup page shows. Security metadata (roles and
    /// their privileges) is read as SYSTEM; submission counts with the caller's rights.
    /// </summary>
    public sealed class GetSetupStatusApi : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var ctx = new PluginContext(serviceProvider);
            ctx.Execution.OutputParameters["Result"] = Json.Serialize(Build(ctx));
        }

        private static SetupStatus Build(PluginContext ctx)
        {
            var status = new SetupStatus();

            var solution = ctx.System.RetrieveMultiple(new QueryExpression("solution")
            {
                ColumnSet = new ColumnSet("version"),
                Criteria = { Conditions = { new ConditionExpression("uniquename", ConditionOperator.Equal, Schema.SolutionName) } },
            }).Entities.FirstOrDefault();
            status.SolutionVersion = solution?.GetAttributeValue<string>("version");

            var last = ctx.User.RetrieveMultiple(new QueryExpression(Schema.Submission)
            {
                ColumnSet = new ColumnSet(C.ReceivedOn, C.RelayVersion),
                TopCount = 1,
                Orders = { new OrderExpression(C.ReceivedOn, OrderType.Descending) },
            }).Entities.FirstOrDefault();
            status.LastSubmissionOn = last?.GetAttributeValue<DateTime?>(C.ReceivedOn)?.ToString("o");
            status.RelayVersion = last?.GetAttributeValue<string>(C.RelayVersion);

            status.ReceivingOver15Min = Count(ctx.User, SubmissionStatus.Receiving, DateTime.UtcNow.AddMinutes(-15));
            status.Failed = Count(ctx.User, SubmissionStatus.Failed, null);

            var serviceUsers = UsersWithRole(ctx.System, Schema.ServiceRole);
            var allowedUsers = new HashSet<Guid>(UsersWithRole(ctx.System, RuleValidator.AllowedTablesRole).Select(u => u.Id));
            status.ApplicationUsers = serviceUsers.Select(u => new AppUserStatus
            {
                Id = u.Id.ToString(),
                Name = u.GetAttributeValue<string>("fullname") ?? "",
                HasServiceRole = true,
                HasAllowedTablesRole = allowedUsers.Contains(u.Id),
            }).ToList();

            var gateway = new OrgGateway(ctx.User, ctx.System);
            // New roles get a few default privileges, and some privileges are shared with helper tables: list only the
            // tables Form Inbox may create, without those helpers.
            var helpers = new HashSet<string> { "customeraddress", "sharepointdata", "sharepointdocument" };
            status.AllowedTables = AllowedTables.Read(ctx.System).Where(t => t.Value.Create && !helpers.Contains(t.Key)).OrderBy(t => t.Key).Select(t => new AllowedTableStatus
            {
                Table = t.Key,
                Label = gateway.GetTable(t.Key)?.DisplayName ?? t.Key,
                Create = t.Value.Create, Read = t.Value.Read, Write = t.Value.Write,
                Append = t.Value.Append, AppendTo = t.Value.AppendTo, Assign = t.Value.Assign,
            }).ToList();

            var appUser = status.ApplicationUsers.Any(u => u.HasAllowedTablesRole);
            status.Checks.Add(new SetupCheck("appUser", appUser, appUser
                ? "The application user has both roles."
                : status.ApplicationUsers.Count == 0
                    ? $"No application user has the role {Schema.ServiceRole} yet."
                    : $"The application user doesn't have the role {RuleValidator.AllowedTablesRole} yet."));
            status.Checks.Add(new SetupCheck("allowedTables", status.AllowedTables.Any(t => t.Create),
                status.AllowedTables.Any(t => t.Create) ? $"Form Inbox may create {status.AllowedTables.Count(t => t.Create)} table(s)." : $"The role {RuleValidator.AllowedTablesRole} doesn't allow creating any table yet."));
            var versionsMatch = status.RelayVersion == null || status.SolutionVersion == null || status.SolutionVersion.StartsWith(status.RelayVersion + ".") || status.SolutionVersion == status.RelayVersion;
            status.Checks.Add(new SetupCheck("versions", versionsMatch, versionsMatch
                ? "The relay and the solution have the same version."
                : $"The relay ({status.RelayVersion}) and the solution ({status.SolutionVersion}) differ. Update both to the same release."));
            status.Checks.Add(new SetupCheck("received", last != null, last != null ? "Submissions are arriving." : "No submission received yet. Send a test submission."));
            status.Checks.Add(new SetupCheck("stuck", status.ReceivingOver15Min == 0, status.ReceivingOver15Min == 0
                ? "No submission is stuck while receiving."
                : $"{status.ReceivingOver15Min} submission(s) have been receiving for more than 15 minutes. Check the relay's alerts."));
            return status;
        }

        private static int Count(IOrganizationService service, int statusValue, DateTime? before)
        {
            var query = new QueryExpression(Schema.Submission) { ColumnSet = new ColumnSet(false), TopCount = 5000 };
            query.Criteria.AddCondition(C.Status, ConditionOperator.Equal, statusValue);
            if (before.HasValue) query.Criteria.AddCondition(C.ReceivedOn, ConditionOperator.LessThan, before.Value);
            return service.RetrieveMultiple(query).Entities.Count;
        }

        private static IEnumerable<Entity> UsersWithRole(IOrganizationService system, string roleName)
        {
            var query = new QueryExpression("systemuser") { ColumnSet = new ColumnSet("fullname", "applicationid"), Distinct = true };
            query.Criteria.AddCondition("applicationid", ConditionOperator.NotNull);
            query.Criteria.AddCondition("isdisabled", ConditionOperator.Equal, false);
            var userRoles = query.AddLink("systemuserroles", "systemuserid", "systemuserid");
            var role = userRoles.AddLink("role", "roleid", "roleid");
            role.LinkCriteria.AddCondition("name", ConditionOperator.Equal, roleName);
            return system.RetrieveMultiple(query).Entities;
        }
    }

    [DataContract]
    public sealed class SetupStatus
    {
        [DataMember(Name = "solutionVersion", Order = 0)] public string? SolutionVersion { get; set; }
        [DataMember(Name = "relayVersion", Order = 1)] public string? RelayVersion { get; set; }
        [DataMember(Name = "lastSubmissionOn", Order = 2)] public string? LastSubmissionOn { get; set; }
        [DataMember(Name = "receivingOver15Min", Order = 3)] public int ReceivingOver15Min { get; set; }
        [DataMember(Name = "failed", Order = 4)] public int Failed { get; set; }
        [DataMember(Name = "applicationUsers", Order = 5)] public List<AppUserStatus> ApplicationUsers { get; set; } = new List<AppUserStatus>();
        [DataMember(Name = "allowedTables", Order = 6)] public List<AllowedTableStatus> AllowedTables { get; set; } = new List<AllowedTableStatus>();
        [DataMember(Name = "checks", Order = 7)] public List<SetupCheck> Checks { get; set; } = new List<SetupCheck>();
    }

    [DataContract]
    public sealed class AppUserStatus
    {
        [DataMember(Name = "id", Order = 0)] public string Id { get; set; } = "";
        [DataMember(Name = "name", Order = 1)] public string Name { get; set; } = "";
        [DataMember(Name = "hasServiceRole", Order = 2)] public bool HasServiceRole { get; set; }
        [DataMember(Name = "hasAllowedTablesRole", Order = 3)] public bool HasAllowedTablesRole { get; set; }
    }

    [DataContract]
    public sealed class AllowedTableStatus
    {
        [DataMember(Name = "table", Order = 0)] public string Table { get; set; } = "";
        [DataMember(Name = "label", Order = 1)] public string Label { get; set; } = "";
        [DataMember(Name = "create", Order = 2)] public bool Create { get; set; }
        [DataMember(Name = "read", Order = 3)] public bool Read { get; set; }
        [DataMember(Name = "write", Order = 4)] public bool Write { get; set; }
        [DataMember(Name = "append", Order = 5)] public bool Append { get; set; }
        [DataMember(Name = "appendTo", Order = 6)] public bool AppendTo { get; set; }
        [DataMember(Name = "assign", Order = 7)] public bool Assign { get; set; }
    }

    [DataContract]
    public sealed class SetupCheck
    {
        public SetupCheck(string id, bool ok, string text) { Id = id; Ok = ok; Text = text; }
        [DataMember(Name = "id", Order = 0)] public string Id { get; set; }
        [DataMember(Name = "ok", Order = 1)] public bool Ok { get; set; }
        [DataMember(Name = "text", Order = 2)] public string Text { get; set; }
    }
}
