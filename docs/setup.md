# Setup, update and uninstall

Hands-on time: about 30 minutes. No command line needed.

## Before you start

- An Azure subscription and a resource group where you're **Owner**, or **Contributor + Role Based Access Control Administrator**. Contributor alone can't create the storage role assignments the relay needs.
- **System Administrator** in the Dataverse environment (Dynamics 365 Sales or Customer Service, or any Power Platform environment with Dataverse).
- The environment URL, e.g. `https://contoso.crm4.dynamics.com` (Power Platform admin center → Environments → your environment → *Environment URL*).

## 1. Import the solution (5 min)

1. Download `FormInbox_managed.zip` from the GitHub release you want to install (check `SHA256SUMS` if you like).
2. In [make.powerapps.com](https://make.powerapps.com), pick the environment → **Solutions** → **Import solution** → choose the zip → **Next** → **Import**.
3. When asked for the environment variable *Form Inbox relay URL*, leave it empty for now; you get the URL in step 2.

The solution's labels are English. If your environment's base language is another one, enable English first (Power Platform admin center → environment → **Settings** → **Languages**), otherwise table and column names may show up empty. The app's navigation has English, Dutch and French titles.

## 2. Deploy the relay (5 min, mostly waiting)

1. Click **Deploy to Azure** in the README of the same release.
2. Choose the subscription, a resource group and a region. Paste the **environment URL** and an **email address for alerts**.
3. **Review + create**. When it's done, open **Outputs** and copy the **relayUrl** and the **clientId**.

The deployment creates a Function app (Flex Consumption, at most 10 instances of 512 MB by default — change *Maximum instance count* if you expect heavy traffic), a storage account (identity-based access, shared keys off, a lifecycle rule for leftover submissions), a user-assigned managed identity, Application Insights with a Log Analytics workspace, and one alert rule. The relay can scale to zero. Check Azure pricing for storage, monitoring and execution in your region.

## 3. Create the application user (3 min)

1. [Power Platform admin center](https://admin.powerplatform.microsoft.com) → **Manage** → **Environments** → your environment → **Settings** → **Users + permissions** → **Application users**.
2. **+ New app user** → **+ Add an app** → search for the **clientId** from step 2 (the managed identity is listed by its name, `forminbox-relay-id`) → **Add**.
3. Business unit: the root business unit. Security roles: **Form Inbox Service**. **Create**.
4. Let it read API key hashes: **Settings** → **Users + permissions** → **Column security profiles** → **Form Inbox Service** → **Users** → **Add** → the same application user. (Without this, API posts are refused; website posts still work.)

## 4. Allow tables (5 min)

Form Inbox only writes to tables you allow, and Dataverse itself enforces it.

1. Still under **Users + permissions** → **Security roles** → **+ New role**. Name it exactly **Form Inbox – allowed tables** (copy the en dash from this role name). Business unit: the root.
2. For every table rules may write to, set the privileges below at **Organization** level (or Business Unit if you know you want that).
3. Save, then assign this role to the same application user (Application users → the user → **Edit security roles**).

| Table | Create | Read | Write | Append | Append To | Assign |
|---|:-:|:-:|:-:|:-:|:-:|:-:|
| **Contact** (contact step) | ✓ | ✓ | | ✓ ¹ | ✓ ² | ✓ ³ |
| **Account** (account step) | ✓ ⁴ | ✓ | | | ✓ ¹ | ✓ ³ |
| **Main record table**, e.g. Case or Kayak rental | ✓ | ✓ | | ✓ ² | ✓ ⁵ | ✓ ³ |

1. Needed to set the account as the new contact's company.
2. Needed when the main record links to the contact or account (lookups).
3. Only when the rule sets an owner (team or user) on user-owned tables.
4. Only when the rule may create accounts.
5. To copy files, enable notes on the target table and grant **Append To** there. With no main record, the target is Contact.

The Setup page (step 5) and the rule designer show what is missing in plain language. Why this role isn't shipped in the solution: importing a managed solution replaces the privileges of every role it contains, so your own grants must live in a role you own.

## 5. Check (1 min)

1. Set the relay URL: make.powerapps.com → **Solutions** → **Default solution** → **Environment variables** → *Form Inbox relay URL* → **New value** → paste the **relayUrl**.
2. Open the **Form Inbox** app → **Setup**. You should see:
   - ✓ the application user exists with both roles;
   - the tables it may write to: ✓ for Create, Read and Append To on each (Append shows – when not granted; only some rules need it, and the rule designer tells you which);
   - the relay version versus the solution version;
   - the last submission received (none yet).

   ![Setup page](media/app-setup.png)

Give the people who work the inbox **Form Inbox Reviewer**, and key users who edit web forms and rules **Form Inbox Manager**, on top of their usual role (e.g. Basic User).

## 6. Create a web form (2 min)

Form Inbox app → **Web forms** → **New**:

- **Name** — e.g. *Kayak booking*.
- **Form key** — generated for you; it's part of the URL `https://<relay>/f/<form key>`.
- **Allowed origins** — the websites that host the form, one per line, e.g. `https://www.example.be`. Scheme, host and port must match exactly.
- **Thank-you page** and **Error page** — on one of the allowed origins. The error page receives `?error=origin`, `rate_limited`, `too_large`, `invalid` or `unavailable`.
- **Locale** — e.g. `nl-BE` for `dd/mm/yyyy` and decimal commas.
- Limits: leave empty for the defaults (20 MB per request, 100 fields, 5 files of 3,750 KB, 5 posts per IP per 10 minutes, 500 website posts per day, `.pdf .jpg .jpeg .png .docx .xlsx .txt`).
- **Notify team** — optional: its members get an in-app notification when a submission needs attention or fails ([notifications](notifications.md)).

Save, then **Copy sample HTML** for a plain website form, or **Generate API key** for a backend. The key is shown once. Allow for the [relay cache when rotating it](api.md#rotating-a-key).

**File sizes:** Dataverse limits attachments to 5 MB by default (*Settings → Email → maximum file size*, `maxuploadfilesize`), measured after base64 encoding, which adds a third. 3,750 KB of raw file is therefore the safe default; raise both together if you need more.

## 7. Web developer (5 min)

- **Plain HTML form:** set `action="https://<relay>/f/<form key>" method="post" enctype="multipart/form-data"`. No JavaScript needed. Don't send `Referrer-Policy: no-referrer` on that page.
- **Backend or form system:** see [api.md](api.md).

## 8. Rules (10 min)

Send one test submission, then follow [rules.md](rules.md): build the rule, test it against the submission, switch it on.

## Retention and the bulk-delete job

Each submission gets a **Delete after** date when it reaches a final status: Spam after 30 days, Converted after 90 days, Failed and Needs attention after 180 days. Create **one** recurring bulk-delete job:

1. Power Platform admin center → environment → **Settings** → **Data management** → **Bulk deletion** → **New**.
2. Look for: **Submissions**, condition **Delete after** *On or before* **Today**.
3. Name it *Form Inbox retention*, run **daily**, and finish.

The worker deletes raw blobs after filing. The Azure lifecycle rule targets leftovers more than 14 days after their last modification. Cleanup runs asynchronously.

## Update

1. Import the new `FormInbox_managed.zip` (Solutions → Import; choose **Upgrade**).
2. Click the **Deploy to Azure** button of the **same release** and enter the same resource group and parameters. The deployment updates the relay in place.
3. Read `CHANGELOG.md` for any extra steps. The Setup page warns when the relay and solution versions differ.

## Uninstall

1. Turn the web forms off (deactivate them), so websites get an error page instead of a timeout.
2. Export anything you need (Submissions view → Export to Excel).
3. Delete the Azure resource group.
4. Delete the solution **Form Inbox**. **This deletes all submissions, web forms and rules**; records created from submissions (contacts, cases…) stay.
5. Remove the leftovers: the application user, the role *Form Inbox – allowed tables* and the bulk-delete job.

## Moving web forms and rules between environments

Web forms and rules are data, not solution components. Recreate them, or move them with the Configuration Migration tool (`pac data` on Windows) or Excel export/import. Owner teams and users in rules refer to ids from the source environment: re-pick them in the designer after moving.
