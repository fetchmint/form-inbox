using System;
using System.Collections.Generic;
using FormInbox.Core.Metadata;

namespace FormInbox.Core
{
    /// <summary>
    /// The engine's only door to Dataverse. The plug-in implements it with IOrganizationService;
    /// tests use an in-memory fake. Reads run with the caller's rights; writes too.
    /// </summary>
    public interface IOrgGateway
    {
        /// <summary>Table metadata, or null when the table doesn't exist.</summary>
        TableInfo? GetTable(string logicalName);

        /// <summary>Privileges of the role "Form Inbox – allowed tables", by table logical name.</summary>
        IReadOnlyDictionary<string, TablePrivileges> GetAllowedTables();

        /// <summary>Active contacts whose email matches (trimmed, case-insensitive), optionally also phone or last name.</summary>
        IReadOnlyList<ContactMatch> FindContacts(string email, string? phone, string? lastName);

        /// <summary>Active accounts with exactly this name.</summary>
        IReadOnlyList<RecordRef> FindAccountsByName(string name);

        /// <summary>True when the team or user can read records of the table (needed to own them).</summary>
        bool OwnerCanRead(string ownerType, Guid ownerId, string table);

        /// <summary>Creates a row and returns its id. Values use the engine's value types (see <see cref="Conversion.LookupValue"/> etc.).</summary>
        Guid Create(string table, IDictionary<string, object?> values);
    }

    public sealed class RecordRef
    {
        public RecordRef(string table, Guid id, string label) { Table = table; Id = id; Label = label; }
        public string Table { get; }
        public Guid Id { get; }
        public string Label { get; }
    }

    public sealed class ContactMatch
    {
        public ContactMatch(Guid id, string label, Guid? parentAccountId, string? parentAccountName)
        {
            Id = id; Label = label; ParentAccountId = parentAccountId; ParentAccountName = parentAccountName;
        }
        public Guid Id { get; }
        public string Label { get; }
        public Guid? ParentAccountId { get; }
        public string? ParentAccountName { get; }
    }
}
