# Fetchmint Form Inbox

**Website forms into Microsoft Dataverse and Dynamics 365.** Point a website form at one URL, or post from a backend with an API key. Every submission lands in an inbox inside Dataverse. Rules a key user maintains decide whether it creates records (contact, account, any allowed table, attachments, owner) or waits for review.

![A website form post becomes a contact and a kayak rental in Dynamics 365](docs/media/demo-submit.gif)

*A website form post becomes a contact and a kayak rental in Dynamics 365, with the attachment, in seconds.*

Screenshots: [testing a rule](docs/media/app-rule-test.png) · [the inbox](docs/media/app-inbox.png) · [a submission](docs/media/app-submission-viewer.png) · [a failed one](docs/media/app-failed.png) · [the rule designer](docs/media/app-rule-designer.png) · [setup check](docs/media/app-setup.png) · [dashboard](docs/media/app-dashboard.png)

- **Works with existing forms.** Change a form's `action`, or post with an API key.
- **One relay for every form.** Changes are rule edits in Dynamics, not developer work.
- **Nothing accepted is lost.** Every submission stays with a status and reason, including spam and failures.
- **Test before switching on.** Dry-run a rule against a real submission first.
- **Avoids duplicate contacts.** Links existing contacts and never overwrites them from a public form.
- **Any allowed table.** Lead, case, opportunity, or your own tables.
- **Handles local formats.** Belgian `dd/mm/yyyy` dates and decimal commas, plus the ISO formats HTML inputs send.
- **Runs in your own Azure.** Managed identity (no client secrets) and no third-party telemetry.

## How it works

```
Website form (POST) ──┐                          ┌── Dataverse solution "Form Inbox" ─────────────┐
                      ├─▶ Relay (Azure Function)▶│ Submission → rules → contact, account, record  │
Backend (API key) ────┘   stores, then answers   │ Model-driven app: inbox, rule designer, setup  │
                                                 └────────────────────────────────────────────────┘
```

The relay is only the front door. It checks the sender, limits abuse, stores the raw submission in Azure Storage, and answers right away. A worker then writes it to Dataverse. Rules, conversion, review, and security all live in Dataverse, where your admin already works. See [docs/architecture.md](docs/architecture.md).

Conversion uses deterministic rules, with no LLM in v1: no per-submission AI costs and no guessing fields out of an email. Once converted, any flow or agent can act on clean data.

### Example rule

> **When** `email` is not empty and `kayak` is one of *single, double* → **find the contact by email or create one** → **create a Kayak rental** (start date ← `date`, type ← `kayak`, customer ← the contact) → **copy the attachments** → **assign to team Bookings** → **convert automatically**.

Switched-on rules run in order, and the first match wins; no match sends the submission to *Needs attention*. See [docs/rules.md](docs/rules.md).

## Install (about 30 minutes, no command line)

**Prerequisites:**

- An Azure resource group where you have **Owner**, or **Contributor** + **Role Based Access Control Administrator** (Contributor alone cannot create storage role assignments).
- **System Administrator** in the Dataverse environment.
- Pages posting directly must not send `Referrer-Policy: no-referrer` (browsers then send `Origin: null`; the default policy works).

1. **Import the solution.** Download `FormInbox_managed.zip` from the [release](https://github.com/fetchmint/form-inbox/releases/tag/v0.1.0) matching the Deploy button below and import it in make.powerapps.com → **Solutions** → **Import**.
2. **Deploy the relay.** [![Deploy to Azure](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Ffetchmint%2Fform-inbox%2Fv0.1.0%2Finfra%2Fazuredeploy.json) Pick a resource group, paste the environment URL, and add an alert email. Note the **relayUrl** and **clientId** outputs.
3. **Create the application user** in the Power Platform admin center with that Client ID and the *Form Inbox Service* role (plus the *Form Inbox Service* column security profile for API keys).
4. **Allow tables.** Create the role *Form Inbox – allowed tables* for the tables rules may write to, and assign it to that application user.
5. **Check setup.** Set the *Form Inbox relay URL* environment variable, then open the *Form Inbox* app → **Setup**.
6. **Create a web form:** name, allowed origins, thank-you page. Copy the sample HTML or generate an API key.
7. **Connect the form:** paste the URL into `action`, or send API requests from a backend.
8. **Build rules:** send a test submission, create a rule, test it, and switch it on.

Full guide with screenshots, role privileges, updates, and uninstall: [docs/setup.md](docs/setup.md).

## Security, privacy and spam

Dataverse enforces table access via your *Form Inbox – allowed tables* role. Raw payloads leave Azure Storage within 14 days (normally seconds after reaching Dataverse), visitor IPs never reach Dataverse, and submissions get a *Delete after* date (30/90/180 days) for a recurring bulk-delete job. See [docs/security.md](docs/security.md) and [docs/privacy.md](docs/privacy.md).

CAPTCHAs no longer separate people from software, and a customer whose AI agent books a kayak is still a real customer. Instead of trying to block every bot, Form Inbox keeps junk cheap to handle and out of the CRM:

1. **Relay limits:** allowed origins (website posts), API keys (API posts), a per-IP rate limit, and a daily cap for website posts. The origin check filters casual abuse; it is not authentication.
2. **Optional honeypot:** a hidden field plus one *Spam* rule catches mass-spam scripts.
3. **Selective auto-conversion:** rules only convert matches; everything else waits in *Needs attention*, where spam is one click.
4. **Bring your own CAPTCHA or bot scoring:** run it in your own form system and post via the API. The relay does not verify CAPTCHAs.

Uploaded files are checked against an allow-list and their first bytes, but are **not virus-scanned**.

## Licensing

- Website visitors need no licence.
- The application user needs no user licence, though it uses your tenant's API request allocation.
- Staff using the app need their regular Dynamics 365 or Power Apps licence.
- This does not bypass licensing: Microsoft's multiplexing rules apply. See the [Microsoft Power Platform licensing guide](https://go.microsoft.com/fwlink/?linkid=2085130).

## What it doesn't do

Form Inbox receives forms; it does not build them. Out of scope for v1:

- building forms, conditional fields, dropdowns loaded from Dataverse, embed scripts, or multi-step forms;
- CAPTCHA verification and virus scanning;
- confirmation emails (use a flow);
- a workflow designer, or more than one main record per rule;
- updating existing contacts from public forms;
- queues, or choosing the owner from the submission;
- multi-select choice columns;
- a UI that edits security roles.

## Documentation

[Setup](docs/setup.md) · [Rules](docs/rules.md) · [API](docs/api.md) · [Security](docs/security.md) · [Privacy](docs/privacy.md) · [Notifications](docs/notifications.md) · [Architecture](docs/architecture.md) · [Development](docs/development.md)

**Verified end to end (2026-12-09):** tested on Dynamics 365 Customer Service across both samples, spam, *Needs attention*, *Failed*, and two simultaneous Converts, with the relay holding only the Form Inbox roles — also deployed on Azure Flex Consumption under its managed identity.

## Support

Free and open source ([MIT](LICENSE)), with best-effort support via GitHub issues and no guarantees or response times. Need help setting it up or extending it? Fetchmint does Dynamics 365 and Power Platform consulting. Security issues: [SECURITY.md](SECURITY.md).

---

Microsoft, Dataverse and Dynamics 365 are trademarks of the Microsoft group of companies. This project is not affiliated with or endorsed by Microsoft.
