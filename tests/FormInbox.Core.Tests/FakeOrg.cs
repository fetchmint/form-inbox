using FormInbox.Core;
using FormInbox.Core.Conversion;
using FormInbox.Core.Engine;
using FormInbox.Core.Metadata;

namespace FormInbox.Core.Tests;

/// <summary>In-memory Dataverse: a few tables with realistic metadata, rows and an allowed-tables role.</summary>
public sealed class FakeOrg : IOrgGateway, ISubmissionStore
{
    public Dictionary<string, TableInfo> Tables { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, TablePrivileges> Allowed { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string Table, Guid Id, Dictionary<string, object?> Values)> Created { get; } = new();
    public List<(Guid Id, string Email, string First, string Last, string? Phone, Guid? Account)> Contacts { get; } = new();
    public List<(Guid Id, string Name)> Accounts { get; } = new();
    public HashSet<(Guid Owner, string Table)> OwnerCannotRead { get; } = new();
    public Dictionary<Guid, StoredSubmission> Submissions { get; } = new();
    public Dictionary<Guid, ConversionResult> Completed { get; } = new();
    public List<RuleRow> Rules { get; } = new();
    public Func<string, Exception?> FailCreate { get; set; } = _ => null;

    public FakeOrg()
    {
        Add(new TableInfo
        {
            LogicalName = "contact", DisplayName = "Contact", DisplayCollectionName = "Contacts", PrimaryIdAttribute = "contactid",
            PrimaryNameAttribute = "fullname", Ownership = Ownership.User,
            Columns =
            {
                Col("contactid", "Contact", ColumnType.Other),
                Col("emailaddress1", "Email", ColumnType.String, max: 100),
                Col("telephone1", "Business Phone", ColumnType.String, max: 50),
                Col("firstname", "First Name", ColumnType.String, max: 50),
                Col("lastname", "Last Name", ColumnType.String, RequiredLevel.ApplicationRequired, max: 50),
                Col("donotbulkemail", "Do not allow Bulk Emails", ColumnType.Boolean),
                new ColumnInfo { LogicalName = "parentcustomerid", DisplayName = "Company Name", Type = ColumnType.Customer, Targets = { "account", "contact" } },
                Col("ownerid", "Owner", ColumnType.Owner, RequiredLevel.SystemRequired),
                Col("createdon", "Created On", ColumnType.DateTime),
            },
        });
        Add(new TableInfo
        {
            LogicalName = "account", DisplayName = "Account", DisplayCollectionName = "Accounts", PrimaryIdAttribute = "accountid",
            PrimaryNameAttribute = "name", Ownership = Ownership.User,
            Columns = { Col("name", "Account Name", ColumnType.String, RequiredLevel.ApplicationRequired, max: 160) },
        });
        Add(new TableInfo
        {
            LogicalName = "incident", DisplayName = "Case", DisplayCollectionName = "Cases", PrimaryIdAttribute = "incidentid",
            PrimaryNameAttribute = "title", Ownership = Ownership.User,
            Columns =
            {
                Col("title", "Case Title", ColumnType.String, RequiredLevel.ApplicationRequired, max: 200),
                Col("description", "Description", ColumnType.Memo, max: 2000),
                new ColumnInfo { LogicalName = "customerid", DisplayName = "Customer", Type = ColumnType.Customer, RequiredLevel = RequiredLevel.SystemRequired, Targets = { "account", "contact" } },
                new ColumnInfo { LogicalName = "caseorigincode", DisplayName = "Origin", Type = ColumnType.Choice, Options = { new(1, "Phone"), new(2, "Email"), new(3, "Web") } },
            },
        });
        Add(new TableInfo
        {
            LogicalName = "kyk_kayakrental", DisplayName = "Kayak rental", DisplayCollectionName = "Kayak rentals", PrimaryIdAttribute = "kyk_kayakrentalid",
            PrimaryNameAttribute = "kyk_name", Ownership = Ownership.User,
            Columns =
            {
                Col("kyk_name", "Name", ColumnType.String, RequiredLevel.ApplicationRequired, max: 100),
                new ColumnInfo { LogicalName = "kyk_startdate", DisplayName = "Start date", Type = ColumnType.DateTime, DateOnly = true, RequiredLevel = RequiredLevel.ApplicationRequired },
                new ColumnInfo { LogicalName = "kyk_kayaktype", DisplayName = "Kayak type", Type = ColumnType.Choice, Options = { new(100000000, "Single kayak"), new(100000001, "Double kayak") } },
                new ColumnInfo { LogicalName = "kyk_price", DisplayName = "Price", Type = ColumnType.Money, Precision = 2 },
                new ColumnInfo { LogicalName = "kyk_people", DisplayName = "People", Type = ColumnType.Integer, MinValue = 1, MaxValue = 10 },
                Col("kyk_newsletter", "Newsletter", ColumnType.Boolean),
                new ColumnInfo { LogicalName = "kyk_customer", DisplayName = "Customer", Type = ColumnType.Lookup, Targets = { "contact" } },
            },
        });
        Add(new TableInfo
        {
            LogicalName = "systemuser", DisplayName = "User", DisplayCollectionName = "Users", PrimaryIdAttribute = "systemuserid",
            PrimaryNameAttribute = "fullname", Ownership = Ownership.BusinessUnit, Columns = { Col("firstname", "First Name", ColumnType.String) },
        });
        foreach (var t in new[] { "contact", "account", "incident", "kyk_kayakrental" }) Allowed[t] = TablePrivileges.All();
    }

    private void Add(TableInfo table) => Tables[table.LogicalName] = table;

    private static ColumnInfo Col(string name, string label, ColumnType type, RequiredLevel required = RequiredLevel.None, int? max = null) =>
        new() { LogicalName = name, DisplayName = label, Type = type, RequiredLevel = required, MaxLength = max };

    public TableInfo? GetTable(string logicalName) => Tables.GetValueOrDefault(logicalName);

    public IReadOnlyDictionary<string, TablePrivileges> GetAllowedTables() => Allowed;

    public IReadOnlyList<ContactMatch> FindContacts(string email, string? phone, string? lastName) =>
        Contacts.Where(c => string.Equals(c.Email, email.Trim(), StringComparison.OrdinalIgnoreCase)
                            && (phone == null || c.Phone == phone)
                            && (lastName == null || string.Equals(c.Last, lastName, StringComparison.OrdinalIgnoreCase)))
            .Select(c => new ContactMatch(c.Id, $"{c.First} {c.Last}", c.Account, c.Account == null ? null : Accounts.First(a => a.Id == c.Account).Name))
            .ToList();

    public IReadOnlyList<RecordRef> FindAccountsByName(string name) =>
        Accounts.Where(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)).Select(a => new RecordRef("account", a.Id, a.Name)).ToList();

    public bool OwnerCanRead(string ownerType, Guid ownerId, string table) => !OwnerCannotRead.Contains((ownerId, table));

    public Guid Create(string table, IDictionary<string, object?> values)
    {
        var failure = FailCreate(table);
        if (failure != null) throw failure;
        var id = Guid.NewGuid();
        Created.Add((table, id, new Dictionary<string, object?>(values)));
        return id;
    }

    public Guid AddContact(string email, string first, string last, string? phone = null, Guid? account = null)
    {
        var id = Guid.NewGuid();
        Contacts.Add((id, email, first, last, phone, account));
        return id;
    }

    public Guid AddAccount(string name)
    {
        var id = Guid.NewGuid();
        Accounts.Add((id, name));
        return id;
    }

    // ISubmissionStore
    public StoredSubmission? Load(Guid submissionId) => Submissions.GetValueOrDefault(submissionId);

    public void Claim(StoredSubmission submission)
    {
        var current = Submissions[submission.Id];
        if (current.RowVersion != submission.RowVersion) throw new InvalidOperationException("row version mismatch");
        current.Status = SubmissionStatus.Converting;
        current.RowVersion = Guid.NewGuid().ToString();
    }

    public IReadOnlyList<RuleRow> LoadRules(Guid webFormId) => Rules;

    public void Complete(Guid submissionId, ConversionResult result)
    {
        Submissions[submissionId].Status = result.Status;
        Submissions[submissionId].Outcome = result.Outcome;
        Completed[submissionId] = result;
    }
}
