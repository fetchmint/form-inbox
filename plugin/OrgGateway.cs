using System;
using System.Collections.Generic;
using System.Linq;
using FormInbox.Core;
using FormInbox.Core.Conversion;
using FormInbox.Core.Engine;
using FormInbox.Core.Metadata;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;

namespace FormInbox.Plugins
{
    /// <summary>The engine's view of Dataverse, on top of IOrganizationService.</summary>
    public sealed class OrgGateway : IOrgGateway
    {
        private const int ObjectDoesNotExist = unchecked((int)0x80040217);
        private readonly IOrganizationService _user;
        private readonly IOrganizationService _system;
        private readonly Dictionary<string, EntityMetadata?> _metadata = new Dictionary<string, EntityMetadata?>(StringComparer.OrdinalIgnoreCase);

        public OrgGateway(IOrganizationService user, IOrganizationService system)
        {
            _user = user;
            _system = system;
        }

        public TableInfo? GetTable(string logicalName)
        {
            var entity = Metadata(logicalName);
            if (entity == null) return null;
            var table = new TableInfo
            {
                LogicalName = entity.LogicalName,
                DisplayName = SentenceLabel(entity.DisplayName, entity.LogicalName, out var english),
                DisplayCollectionName = SentenceLabel(entity.DisplayCollectionName, entity.LogicalName, out _),
                EnglishLabels = english,
                PrimaryIdAttribute = entity.PrimaryIdAttribute,
                PrimaryNameAttribute = entity.PrimaryNameAttribute ?? "",
                IsCustomizable = entity.IsCustomizable?.Value ?? false,
                IsIntersect = entity.IsIntersect ?? false,
                Ownership = entity.OwnershipType == OwnershipTypes.UserOwned ? Ownership.User
                    : entity.OwnershipType == OwnershipTypes.OrganizationOwned ? Ownership.Organization
                    : entity.OwnershipType == OwnershipTypes.BusinessOwned ? Ownership.BusinessUnit
                    : entity.OwnershipType == OwnershipTypes.None ? Ownership.None : Ownership.Other,
            };
            foreach (var attribute in entity.Attributes.Where(a => a.AttributeOf == null))
            {
                table.Columns.Add(Column(attribute));
            }
            return table;
        }

        private static ColumnInfo Column(AttributeMetadata a)
        {
            var column = new ColumnInfo
            {
                LogicalName = a.LogicalName,
                DisplayName = SentenceLabel(a.DisplayName, a.LogicalName, out _),
                IsValidForCreate = a.IsValidForCreate ?? false,
                RequiredLevel = a.RequiredLevel?.Value == AttributeRequiredLevel.SystemRequired ? RequiredLevel.SystemRequired
                    : a.RequiredLevel?.Value == AttributeRequiredLevel.ApplicationRequired ? RequiredLevel.ApplicationRequired
                    : a.RequiredLevel?.Value == AttributeRequiredLevel.Recommended ? RequiredLevel.Recommended
                    : RequiredLevel.None,
            };
            switch (a)
            {
                case StringAttributeMetadata s: column.Type = ColumnType.String; column.MaxLength = s.MaxLength; break;
                case MemoAttributeMetadata m: column.Type = ColumnType.Memo; column.MaxLength = m.MaxLength; break;
                case IntegerAttributeMetadata i: column.Type = ColumnType.Integer; column.MinValue = i.MinValue; column.MaxValue = i.MaxValue; break;
                case BigIntAttributeMetadata _: column.Type = ColumnType.BigInt; break;
                case DecimalAttributeMetadata d: column.Type = ColumnType.Decimal; column.MinValue = d.MinValue; column.MaxValue = d.MaxValue; column.Precision = d.Precision; break;
                case DoubleAttributeMetadata d: column.Type = ColumnType.Double; column.MinValue = (decimal?)d.MinValue; column.MaxValue = (decimal?)d.MaxValue; column.Precision = d.Precision; break;
                case MoneyAttributeMetadata m: column.Type = ColumnType.Money; column.MinValue = (decimal?)m.MinValue; column.MaxValue = (decimal?)m.MaxValue; column.Precision = m.Precision; break;
                case DateTimeAttributeMetadata dt: column.Type = ColumnType.DateTime; column.DateOnly = dt.Format == DateTimeFormat.DateOnly; break;
                case BooleanAttributeMetadata _: column.Type = ColumnType.Boolean; break;
                case PicklistAttributeMetadata p:
                    column.Type = ColumnType.Choice;
                    column.Options.AddRange(p.OptionSet.Options.Where(o => o.Value.HasValue).Select(o => new ChoiceOption(o.Value!.Value, Label(o.Label, o.Value.ToString()))));
                    break;
                case LookupAttributeMetadata l:
                    column.Type = a.AttributeType == AttributeTypeCode.Customer ? ColumnType.Customer
                        : a.AttributeType == AttributeTypeCode.Owner ? ColumnType.Owner
                        : a.AttributeType == AttributeTypeCode.Lookup ? ColumnType.Lookup : ColumnType.Other;
                    column.Targets.AddRange(l.Targets ?? new string[0]);
                    break;
                default: column.Type = ColumnType.Other; break;
            }
            return column;
        }

        private EntityMetadata? Metadata(string logicalName)
        {
            if (_metadata.TryGetValue(logicalName, out var cached)) return cached;
            EntityMetadata? entity;
            try
            {
                var response = (RetrieveEntityResponse)_user.Execute(new RetrieveEntityRequest
                {
                    LogicalName = logicalName,
                    EntityFilters = EntityFilters.Attributes | EntityFilters.Privileges,
                });
                entity = response.EntityMetadata;
            }
            catch (System.ServiceModel.FaultException<OrganizationServiceFault> ex)
                when (ex.Detail.ErrorCode == ObjectDoesNotExist || (ex.Detail.Message ?? "").IndexOf("Could not find", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                entity = null; // Table doesn't exist. Anything else (e.g. a missing privilege) must surface as itself.
            }
            _metadata[logicalName] = entity;
            return entity;
        }

        public IReadOnlyDictionary<string, TablePrivileges> GetAllowedTables() => AllowedTables.Read(_system);

        public IReadOnlyList<ContactMatch> FindContacts(string email, string? phone, string? lastName)
        {
            var query = new QueryExpression("contact")
            {
                ColumnSet = new ColumnSet("fullname", "emailaddress1", "parentcustomerid"),
                TopCount = 5,
                Criteria =
                {
                    Conditions =
                    {
                        new ConditionExpression("statecode", ConditionOperator.Equal, 0),
                        new ConditionExpression("emailaddress1", ConditionOperator.Equal, email.Trim()),
                    },
                },
            };
            if (phone != null) query.Criteria.AddCondition("telephone1", ConditionOperator.Equal, phone.Trim());
            if (lastName != null) query.Criteria.AddCondition("lastname", ConditionOperator.Equal, lastName.Trim());

            return _user.RetrieveMultiple(query).Entities.Select(e =>
            {
                var parent = e.GetAttributeValue<EntityReference>("parentcustomerid");
                var account = parent != null && parent.LogicalName == "account" ? parent : null;
                return new ContactMatch(e.Id, e.GetAttributeValue<string>("fullname") ?? email, account?.Id, account?.Name);
            }).ToList();
        }

        public IReadOnlyList<RecordRef> FindAccountsByName(string name)
        {
            var query = new QueryExpression("account") { ColumnSet = new ColumnSet("name"), TopCount = 5 };
            query.Criteria.AddCondition("statecode", ConditionOperator.Equal, 0);
            query.Criteria.AddCondition("name", ConditionOperator.Equal, name.Trim());
            return _user.RetrieveMultiple(query).Entities.Select(e => new RecordRef("account", e.Id, e.GetAttributeValue<string>("name") ?? name)).ToList();
        }

        public bool OwnerCanRead(string ownerType, Guid ownerId, string table)
        {
            var read = Metadata(table)?.Privileges?.FirstOrDefault(p => p.PrivilegeType == PrivilegeType.Read);
            if (read == null) return false;
            RolePrivilege[] privileges;
            if (ownerType == "team")
            {
                privileges = ((RetrieveTeamPrivilegesResponse)_system.Execute(new RetrieveTeamPrivilegesRequest { TeamId = ownerId })).RolePrivileges;
            }
            else
            {
                privileges = ((RetrieveUserPrivilegesResponse)_system.Execute(new RetrieveUserPrivilegesRequest { UserId = ownerId })).RolePrivileges;
            }
            return privileges.Any(p => p.PrivilegeId == read.PrivilegeId);
        }

        public Guid Create(string table, IDictionary<string, object?> values)
        {
            var entity = new Entity(table);
            foreach (var pair in values)
            {
                entity[pair.Key] = ToSdk(pair.Value);
            }
            return _user.Create(entity);
        }

        public static object? ToSdk(object? value)
        {
            switch (value)
            {
                case ChoiceValue c: return new OptionSetValue(c.Value);
                case MoneyValue m: return new Money(m.Value);
                case LookupValue l: return new EntityReference(l.Table, l.Id);
                default: return value;
            }
        }

        private const int EnglishLanguage = 1033;

        /// <summary>
        /// Labels go into English sentences (summaries, outcomes, messages), so the English label is picked explicitly.
        /// UserLocalizedLabel isn't enough: it follows the caller's language, and when a table has no English label at all
        /// (e.g. a Dynamics app installed before English was enabled) it falls back to the base language.
        /// </summary>
        private static string? EnglishLabel(Label? label) =>
            label?.LocalizedLabels?.FirstOrDefault(l => l.LanguageCode == EnglishLanguage && !string.IsNullOrWhiteSpace(l.Label))?.Label;

        private static string OriginalLabel(Label? label, string? fallback) =>
            label?.UserLocalizedLabel?.Label ?? label?.LocalizedLabels?.FirstOrDefault()?.Label ?? fallback ?? "";

        /// <summary>The English label, or the original one in quotes ("Aanvraag") so it reads as a name in an English sentence.</summary>
        private static string SentenceLabel(Label? label, string? fallback, out bool english)
        {
            var en = EnglishLabel(label);
            english = en != null;
            return en ?? "\"" + OriginalLabel(label, fallback) + "\"";
        }

        /// <summary>Choice labels: English when there is one, otherwise the original (unquoted, so submitted text can match it).</summary>
        private static string Label(Label? label, string? fallback) => EnglishLabel(label) ?? OriginalLabel(label, fallback);
    }
}
