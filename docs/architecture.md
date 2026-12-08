# Architecture

```
Website form (direct POST) ─┐                      ┌──────────── Dataverse solution "Form Inbox" ─────────────┐
                            ├─▶ Relay (Azure Fn) ─▶│ Submission (Receiving → New) + attachments as notes      │
Backend (POST + API key) ───┘   blob + queue,      │   └─ async plug-in on New ─▶ ConvertSubmission Custom API │
                                never loses        │       (claim → contact/account/main record/owner, 1 txn) │
                                                   │      ─▶ then copy attachments (deterministic ids)        │
                                                   │ Model-driven app: Web forms · Submissions · Rules · Setup │
                                                   │ React PCF: Rule designer · Submission viewer · Setup      │
                                                   └──────────────────────────────────────────────────────────┘
```

## Who does what

| Part | Responsibility | Not its job |
|---|---|---|
| **Relay** (`relay/`, Azure Functions, .NET 10 isolated, Flex Consumption) | Authenticate the sender (allowed origin or API key), limit abuse (size, files, rate, daily cap), store the raw submission in Blob storage, put a pointer on a queue, answer. A queue worker writes the Submission and its attachment notes to Dataverse. | Business logic, field validation, spam scoring, CAPTCHA verification. |
| **Dataverse solution** (`solution/`, `plugin/`, `pcf/`) | Configuration (web forms, rules), the inbox, conversion, review, security, notifications, retention. | Receiving anonymous posts (Dataverse can't). |
| **Core engine** (`core/`, `net462;net10.0`) | Rule model, conditions, value conversion, matching decisions, validation, plan and executor. Shared by the plug-in, the Custom APIs and `TestRule`, so a dry run never differs from the real run. | I/O: it talks to Dataverse only through `IOrgGateway`. |

## How a submission flows

1. The browser or backend posts to `/f/{formKey}`. The relay loads the web form settings (cached 60 s), checks origin or API key, rate and limits while streaming.
2. The relay writes the files and an envelope (`envelope.json`: the payload + metadata) to Blob storage, then puts a 1 KB pointer on the queue, then answers (303 to the thank-you page, or `202 {submissionId}`). If storing fails, the visitor gets the error page and nothing was accepted.
3. The worker creates the Submission **create-only** with status *Receiving* (an existing one continues from its current state, and a status never moves backwards), creates each attachment note with a deterministic id (UUIDv5 of submission id + index), sets *New*, then deletes the blobs. Transient errors are retried; a daily sweeper re-queues anything stuck and alerts after 7 days.
4. *New* triggers an asynchronous plug-in, running as the relay's service identity. It calls the **ConvertSubmission** Custom API, which claims the submission with a row-version check and then writes all records in one transaction: all or nothing. A second click or a retry that loses the claim changes nothing.
5. *Converted* triggers the copy of attachments to the created record, outside the transaction (large files would slow the synchronous call down). *Needs attention* and *Failed* trigger in-app notifications. Every final status gets a *delete after* date.

## Platform choices

- **Custom APIs** (`fmint_ConvertSubmission`, `fmint_TestRule`, `fmint_GenerateApiKey`, `fmint_GetSetupStatus`) rather than custom workflow activities or actions: typed, privilege-checked, callable from the app, flows and the plug-in.
- **One plug-in package** (`fmint_FormInbox.Plugins`, .NET Framework 4.6.2) with the core engine as a dependent assembly. JSON uses `DataContractJsonSerializer`, which is part of .NET Framework, so the sandbox needs nothing extra.
- **React code components** (virtual PCF controls) using the platform's React 16.14 and Fluent UI 9.46 — no bundled React, covered by existing licences, shipped in the solution.
- **A user-assigned managed identity** for the relay: no client secrets anywhere. The relay calls the Dataverse Web API with `HttpClient`; the full Dataverse SDK would only slow down cold starts.
- **Storage with shared keys disabled**: blobs (payloads and files, deleted after 14 days at the latest), a queue (pointers) and a table (rate counters).

## Rejected alternatives

- **A Logic App per form** — a developer job for every change, and failures are invisible to the business.
- **A Power Automate HTTP trigger** — premium per flow, poor with files, no origin check or rate limit.
- **A code app** — needs Premium licences and lives outside the model-driven app.
- **A separate React web app** — a second login and hosting to run.
- **A workflow designer** — a fixed sequence of optional steps is easier to understand and to test.
- **`ExecuteTransactionRequest` inside plug-ins** — flagged by Solution Checker; the Custom API's main operation already is one transaction.
