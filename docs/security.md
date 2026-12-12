# Security

## In one paragraph

The public relay runs in **your** Azure subscription. Its user-assigned managed identity accesses storage and Dataverse without a client secret. Give the corresponding application user two roles, *Form Inbox Service* (shipped) and *Form Inbox – allowed tables* (yours). The [relay’s own logs](../relay/Log.cs) go to your Application Insights and use identifiers, stages and error codes. Check host and platform telemetry separately.

## Blast radius, stated plainly

The relay's identity can create Submissions and notes, read web forms and rules, change web form settings (it needs Write to record known field names, so it could also change allowed origins or the thank-you page), and **create and read the tables you put in the allowed-tables role**. The relay's own code only writes Submissions, notes and the known-fields list; automatic conversion runs inside Dataverse, as that identity, through the plug-in. If the relay or its identity were compromised, an attacker could create records in the allowed tables (and read them). They couldn't touch other tables, security roles or users.

Clients who need strict separation can use a second identity: one application user for the relay with only *Form Inbox Service*, and a second one that triggers conversion (for example a flow under a separate app user that sets *New*). That isn't built in v1.

## Privilege matrix

All privileges at Organization level. "—" = none.

| Table | Form Inbox Reviewer | Form Inbox Manager | Form Inbox Service | Form Inbox – allowed tables (yours) |
|---|---|---|---|---|
| Submission | Read, Write, Append, Append To | + Delete | Create, Read, Write, Append, Append To | — |
| Web form | Read, Append To | Create, Read, Write, Delete, Append, Append To | Read, Write ¹, Append To | — |
| Rule | Read, Append To | Create, Read, Write, Delete, Append, Append To | Read, Append To | — |
| Note (attachments) | Create, Read, Append | Create, Read, Append | Create, Read, Append | — |
| In-app notification | — | — | Create | — |
| User, Team | (Basic User) | (Basic User) | Read ², Append To on User ⁴ | — |
| Platform basics: table/column/relationship/choice/key metadata, Organization, Currency; its own system jobs | (Basic User) | (Basic User) | Read ³ | — |
| Contact, Account, main tables | (their usual role) | (their usual role) | — | per [setup step 4](setup.md#4-allow-tables-5-min) |

1. Only the *known fields* list is written by the relay.
2. To find the members of a web form's notify team.
3. An application user has no Basic User role: without these, rules can't read table metadata, notes can't be created (Dataverse checks read access to the system job it queues), and the conversion step doesn't run. Its own system jobs only (User level); the rest Organization level.
4. To record *Converted by* on the submission.

Extra protections:

- **API key hash**: column-secured. The column security profile *Form Inbox Service* grants read to the relay's application user only. Nobody can write it except the `fmint_GenerateApiKey` Custom API, which requires the Write privilege on Web form (Managers). Only a SHA-256 hash and an 8-character prefix are stored; the key is shown once.
- **What a rule can do.** Automatic conversion runs as the service identity, so a Manager who writes a rule acts with *that identity's* allowed-table rights — even on tables the Manager can't write to personally — and can assign new records to any team or user that can read the table. Give *Form Inbox Manager* only to people you'd trust with that. Rules are validated on top: Form Inbox's own tables and system/security tables (users, teams, roles, privileges, plug-ins, solutions, …) are refused even if allowed; system and audit columns (owner, created on/by, `overriddencreatedon`, …) can't be mapped; lookups can only point to the contact or account found or created by the same rule, never to an id typed into the rule.
- **Manual Convert** runs with the clicking user's own rights. **Test rule** runs with the key user's read rights and writes nothing.
- **Existing contacts are never updated** from a public form.
- **Status changes are guarded** by a synchronous plug-in: nothing leaves *Converted*, and only `fmint_ConvertSubmission` can claim or finish a conversion, so a stale form or a direct API call can't trigger a second conversion.
- Read and Append To in the allowed-tables role only count at Business Unit level or higher: at User level the service identity wouldn't see existing contacts and would create duplicates.

### Known consequences (by design)

- A visitor who types an existing company name is linked to that account, and a new contact gets it as its company.
- Without a main record, attachments are copied to the contact matched by email — which may be an existing customer. Use a main record (or no attachment step) if that matters.
- The relay caches form settings for 60 seconds. If an instance exhausts its lookup budget, it can use older settings until it can refresh them. This affects key rotation, deactivation and limit changes.
- The daily cap for website posts can be used up by a flood from many addresses; API posts are unaffected.
- An `Idempotency-Key` reused after the original submission was deleted by retention creates a new submission.

## Data flow and where personal data lives

| Where | What | How long |
|---|---|---|
| Visitor's browser → relay | the form post over HTTPS | — |
| Azure Blob storage | raw payload and files | until filed in Dataverse, with a lifecycle rule for leftovers more than 14 days past modification |
| Azure Table storage | a salted hash of the visitor's IP with a 10-minute window, for rate limiting | rows are cleaned up after 2 days |
| Application Insights (relay events) | ids, stages, error codes and HTTP status codes | 30 days (workspace retention) |
| Dataverse: Submission + notes | payload, sender email, contact link, trace, outcome | until *delete after* (30/90/180 days) and the bulk-delete job |
| Dataverse: created records | contact, account, main record, copied notes | your own policy |

Visitor IP addresses are never stored in Dataverse. See [privacy.md](privacy.md) for erasure requests and consent.

## Relay hardening

- Origin check for website posts: `Origin` (or `Referer`) must match an allowed origin exactly; redirect targets are re-checked against the allowed origins when sending. The origin check filters casual abuse; it isn't authentication.
- API keys only in the `X-Api-Key` header, compared in constant time, never accepted in the query string.
- Limits enforced while streaming: request size, number of fields and files, file size, extension allow-list plus a magic-byte check, sanitised file names.
- Rate per client IP per form (from the platform-appended `X-Forwarded-For` entry, not the caller-supplied one) and a daily cap for website posts.
- All OData filter values are escaped and metadata names are checked against a strict pattern.
- Files are **not** virus-scanned. Treat attachments like email attachments.

## Reporting a vulnerability

See [SECURITY.md](../SECURITY.md).
