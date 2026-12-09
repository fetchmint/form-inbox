using System;
using System.Collections.Generic;
using System.Linq;
using FormInbox.Core.Conversion;

namespace FormInbox.Core.Engine
{
    /// <summary>
    /// Writes a plan: account, then contact, then main record. Runs inside ConvertSubmission's
    /// transaction, so a failure leaves no records at all.
    /// </summary>
    public static class PlanExecutor
    {
        public static List<CreatedRecord> Execute(Plan plan, IOrgGateway gateway)
        {
            var ids = new Dictionary<string, Guid>();
            var result = new List<CreatedRecord>();
            foreach (var record in plan.Records)
            {
                if (!record.IsNew)
                {
                    ids[record.Step] = record.ExistingId!.Value;
                    result.Add(new CreatedRecord { Table = record.Table, TableLabel = record.TableLabel, Id = record.ExistingId.Value.ToString(), Label = record.Label, Action = "linked" });
                    continue;
                }

                var values = new Dictionary<string, object?>();
                foreach (var value in record.Values)
                {
                    values[value.Column] = value.Value is PlannedLookup planned
                        ? new LookupValue(planned.Step == "contact" ? "contact" : "account", ids[planned.Step])
                        : value.Value;
                }
                var id = gateway.Create(record.Table, values);
                ids[record.Step] = id;
                result.Add(new CreatedRecord { Table = record.Table, TableLabel = record.TableLabel, Id = id.ToString(), Label = record.Label, Action = "created" });
            }
            return result;
        }

        /// <summary>The record attachments go to after conversion, if any.</summary>
        public static CreatedRecord? AttachmentTarget(Plan plan, IEnumerable<CreatedRecord> records)
        {
            if (plan.AttachmentTarget == null) return null;
            var target = plan.AttachmentTarget == "main" ? plan.Main : plan.Contact;
            return target == null ? null : records.FirstOrDefault(r => r.Table == target.Table);
        }
    }
}
