using System;
using System.Collections.Generic;
using System.Security;
using FormInbox.Core.Engine;
using FormInbox.Core.Metadata;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace FormInbox.Plugins
{
    /// <summary>
    /// Reads the privileges of the role "Form Inbox – allowed tables" directly from the role
    /// (root business unit copy), not through RetrieveUserPrivileges.
    /// </summary>
    internal static class AllowedTables
    {
        private const int ReadRight = 1, WriteRight = 2, AppendRight = 4, AppendToRight = 16, CreateRight = 32, AssignRight = 524288;

        public static Dictionary<string, TablePrivileges> Read(IOrganizationService system) => ForRole(system, RuleValidator.AllowedTablesRole);

        public static Dictionary<string, TablePrivileges> ForRole(IOrganizationService system, string roleName)
        {
            var fetch = $@"<fetch>
  <entity name='roleprivileges'>
    <attribute name='privilegedepthmask' />
    <link-entity name='role' from='roleid' to='roleid' alias='r'>
      <filter>
        <condition attribute='name' operator='eq' value='{SecurityElement.Escape(roleName)}' />
        <condition attribute='parentroleid' operator='null' />
      </filter>
    </link-entity>
    <link-entity name='privilege' from='privilegeid' to='privilegeid' alias='p'>
      <attribute name='accessright' />
      <link-entity name='privilegeobjecttypecodes' from='privilegeid' to='privilegeid' alias='o'>
        <attribute name='objecttypecode' />
      </link-entity>
    </link-entity>
  </entity>
</fetch>";
            var result = new Dictionary<string, TablePrivileges>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in system.RetrieveMultiple(new FetchExpression(fetch)).Entities)
            {
                var table = Aliased<string>(row, "o.objecttypecode");
                var right = Aliased<int>(row, "p.accessright");
                if (string.IsNullOrEmpty(table) || table == "none") continue;
                if (!result.TryGetValue(table!, out var privileges)) result[table!] = privileges = new TablePrivileges();
                switch (right)
                {
                    case ReadRight: privileges.Read = true; break;
                    case WriteRight: privileges.Write = true; break;
                    case AppendRight: privileges.Append = true; break;
                    case AppendToRight: privileges.AppendTo = true; break;
                    case CreateRight: privileges.Create = true; break;
                    case AssignRight: privileges.Assign = true; break;
                }
            }
            return result;
        }

        private static T Aliased<T>(Entity row, string name)
        {
            if (!row.Contains(name)) return default!;
            var value = ((AliasedValue)row[name]).Value;
            if (value is OptionSetValue option) value = option.Value;
            return value is T typed ? typed : default!;
        }
    }
}
