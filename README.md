# Fetchmint Form Inbox

**Website forms into Microsoft Dataverse and Dynamics 365.** Your website form posts to one URL. Every submission lands in an inbox inside Dataverse, and rules that a key user edits decide whether it automatically becomes real records — contact, account, any table, attachments, owner — or waits for review.

![A website form post becomes a contact and a kayak rental in Dynamics 365](docs/media/demo-submit.gif)

*A website form post becomes a contact and a kayak rental in Dynamics 365, with the attachment, in seconds.*

More: [testing a rule](docs/media/app-rule-test.png) · [the inbox](docs/media/app-inbox.png) · [a submission](docs/media/app-submission-viewer.png) · [a failed one](docs/media/app-failed.png) · [the rule designer](docs/media/app-rule-designer.png) · [setup check](docs/media/app-setup.png) · [dashboard](docs/media/app-dashboard.png)

- **Works with the form you already have.** Change the form's `action`, or send a request with an API key.
- **One relay for every form.** Changes are rule edits in Dynamics, not developer work.
- **Nothing accepted is ever lost.** Every submission is kept with a status and a reason, including spam and failures.
- **Test a rule against a real submission** before you switch it on.
- **Links to existing contacts** instead of creating duplicates.
- **Any table:** lead, case, opportunity, or your own.
- **Understands Belgian input:** `dd/mm/yyyy` and decimal commas.
- **Runs in your own Azure.** No secrets (managed identity), no telemetry to anyone but you.

## How it works

```
Website form (POST) ──┐                         ┌── Dataverse solution "Form Inbox" ─────────────┐
                      ├─▶ Relay (Azure Function)▶│ Submission → rules → contact, account, record   │
Backend (API key) ────┘   stores, then answers   │ Model-driven app: inbox, rule designer, setup   │
                                                 └─────────────────────────────────────────────────┘
```

The relay is only the front door: it checks where a post comes from, limits abuse, stores the raw submission in Azure Storage and answers right away. A worker then writes it to Dataverse. Everything else — rules, conversion, review, security — lives in a Dataverse solution, where your admin already works. Read more in [docs/architecture.md](docs/architecture.md).

Form Inbox delivers clean, complete, traceable records from structured forms with deterministic rules, without per-submission AI costs or guessing fields back out of an email. Agents work better on clean data: after conversion, any agent or flow can act on the record. There is no LLM in v1.

## Prerequisites

- An Azure resource group where you're **Owner**, or Contributor + Role Based Access Control Administrator (Contributor alone can't create the storage role assignments).
- **System Administrator** in the Dataverse environment.
- Pages that post directly must not send `Referrer-Policy: no-referrer` (browsers then send `Origin: null`). The default policy is fine.

## Install (about 30 minutes, no command line)

1. **Import the solution.** Download `FormInbox_managed.zip` from the [release](https://github.com/fetchmint/form-inbox/releases/tag/v0.1.0) whose Deploy button you use below and import it in make.powerapps.com → Solutions → Import.
2. **Deploy the relay.** [![Deploy to Azure](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Ffetchmint%2Fform-inbox%2Fv0.1.0%2Finfra%2Fazuredeploy.json) Pick a resource group, paste the environment URL and an email address for alerts. Note the **Relay URL** and **Client ID** outputs.
3. **Create the application user** in the Power Platform admin center with that Client ID and the role *Form Inbox Service*.
4. **Allow tables.** Create the role *Form Inbox – allowed tables* with the tables rules may write to and assign it to the same application user.
5. **Check.** Set the environment variable *Form Inbox relay URL*, open the *Form Inbox* app → **Setup**.
6. **Create a web form:** name, allowed origins, thank-you page. Copy the sample HTML or generate an API key.
7. **Web developer:** paste the URL into the form's `action`, or configure the request.
8. **Rules:** send a test submission, build a rule in the designer, test it, switch it on.

Step-by-step with screenshots, updates and uninstall: [docs/setup.md](docs/setup.md).

## A rule, for example

> **When** `email` is not empty and `kayak` is one of *single, double* → **find the contact by email or create one** → **create a Kayak rental** (start date ← `date`, type ← `kayak`, customer ← the contact) → **copy the attachments** → **assign to team Bookings** → **convert automatically**.

The first switched-on rule in order whose conditions match wins; no match means *Needs attention*. See [docs/rules.md](docs/rules.md).

## What about spam?

CAPTCHAs no longer separate people from software, and a customer who asks their AI agent to book a kayak is a real customer. So the goal isn't "human versus bot": junk should be cheap to handle and never pollute the CRM.

1. **The relay limits abuse:** allowed origins (website posts), API keys (API posts), a rate per IP and a daily cap for website posts. The origin check filters casual abuse; it isn't authentication.
2. **A honeypot, if you want one:** a hidden field on your form and one Spam rule. It catches the cheap mass-spam scripts that still send most form spam.
3. **Rules only auto-convert what looks right.** Everything else waits in *Needs attention*, where spam is one click.
4. **Want a CAPTCHA or bot scoring?** Let your own form system do it and post the result through the API. The relay doesn't verify CAPTCHAs.

Files are checked against an allow-list and their first bytes, but they are **not virus-scanned**.

## Licensing

- Website visitors don't need a licence.
- The application user needs no user licence, but it uses your tenant's API request allocation.
- Staff who use the app need their normal Dynamics 365 or Power Apps licence.
- This is not a way to avoid licences: Microsoft's multiplexing rules apply. See the [Microsoft Power Platform licensing guide](https://go.microsoft.com/fwlink/?linkid=2085130).

## What it doesn't do

Form Inbox receives forms; it doesn't build them. Out of scope for v1:

- building forms, conditional fields, dropdowns loaded from Dataverse, embed scripts, multi-step forms;
- CAPTCHA verification and virus scanning;
- confirmation emails (use a flow);
- a workflow designer, or more than one main record per rule;
- updating existing contacts from public forms;
- queues, or choosing the owner from the submission;
- multi-select choice columns;
- a UI that edits security roles.

Verified end to end on a Dynamics 365 Customer Service environment on 2026-12-09: both samples, spam, *Needs attention*, *Failed*, two simultaneous Converts, with the relay's identity holding only the Form Inbox roles — also with the relay deployed on Azure Flex Consumption under its managed identity.

## Documentation

[Setup](docs/setup.md) · [Rules](docs/rules.md) · [API](docs/api.md) · [Security](docs/security.md) · [Privacy](docs/privacy.md) · [Notifications](docs/notifications.md) · [Architecture](docs/architecture.md) · [Development](docs/development.md)

## Support

Best-effort via GitHub issues, with no guarantees or response times. Need help setting it up or extending it? Fetchmint does Dynamics 365 and Power Platform consulting.

Security issues: see [SECURITY.md](SECURITY.md). License: [MIT](LICENSE).

---

Microsoft, Dataverse and Dynamics 365 are trademarks of the Microsoft group of companies. This project is not affiliated with or endorsed by Microsoft.
