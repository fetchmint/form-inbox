# Rules: a walkthrough for key users

A **rule** decides what a submission becomes. Every web form has its own rules, in order. When a submission arrives, Form Inbox tries the rules that are **switched on**, from top to bottom; the **first rule whose conditions all match wins**. If none match, the submission waits in *Needs attention*.

![Rule designer](media/app-rule-designer.png)

## 1. Send a test submission first

Fill in the website form once (or use `samples/api.sh`). It appears under **Submissions**. Open it: the *Submission viewer* shows every field the form sent, like `email`, `first_name`, `date`. These field names are what rules work with; the designer also suggests them.

![Submission viewer](media/app-submission-viewer.png)

## 2. Create a rule

Open the web form → **Rules** → **New rule**. Give it a name and an order (lower runs first). The designer shows the rule as cards.

### When — all conditions must be true

| Condition | Example |
|---|---|
| a field is empty / not empty | `email` is not empty |
| a field equals / contains a value | `subject` contains `invoice` |
| a field is one of several values | `kayak` is one of `single, double` |
| the source is the website form or the API | source is website form |
| a contact with this email exists / doesn't exist | no contact with this email exists |

Text is compared without caring about upper/lower case or extra spaces. A field that contains only spaces counts as empty. A rule without conditions matches everything.

### Then — steps in a fixed order, each optional

1. **Spam** — mark as spam and stop. Use it for a honeypot: a hidden field `website` on your form, and a rule *"website is not empty → spam"* placed first.
2. **Contact** — find the contact by email (and optionally also phone or last name). One match links that contact. No match creates a contact with the columns you map. Multiple matches go to *Needs attention*. A blank phone or last name required for matching also sends the contact step to *Needs attention* (unreleased). In v0.1.0, use a **not empty** condition for that field to prevent a fallback to email alone. **Existing contacts are never updated from a form**: an email address isn't proof of identity, so a stranger can't overwrite a customer's details.
3. **Account** — use the contact's account, or find an account by its exact name (from a field like `company`), and optionally create it. A new contact gets the account as its company.
4. **Main record** — any table your admin allowed (lead, case, opportunity, *Kayak rental*…). Map each column to a form field, a fixed value, or the contact/account from steps 2–3. Picking a table pre-fills its required columns.
5. **Attachments** — copy the submitted files to the main record (or to the contact if there's no main record).
6. **Owner** — a team or user that owns the new records.
7. **Finish** — *convert automatically*, or *send for review*: nothing is created and the submission waits in *Needs attention* with this rule already chosen; a reviewer clicks **Convert**.

### How values are read

| Column type | What works |
|---|---|
| Text | anything; repeated fields (checkboxes) are joined: `sea, river` |
| Whole number, decimal, currency | the web form's locale: `12,50`, `1.234,50`, `1.500` (fifteen hundred) for nl-BE / fr-BE; otherwise `12.5` as HTML number inputs send it. Ambiguous text like `1.2.3` fails instead of being guessed |
| Date | `2026-03-14` (HTML date inputs) first, then the locale: `14/03/2026`, `14-03-2026`, `14.3.2026`. Impossible dates such as `31/02/2026` fail. Times without a time zone are stored as UTC, so prefer *Date only* columns |
| Yes/No | `on`, `yes`, `ja`, `oui`, `1`, `true` → Yes. An unticked checkbox isn't sent at all → No. *Invert* stores the opposite (newsletter ticked → *Do not allow bulk email* = No) |
| Choice | with a value map, **only** the mapped values (`double` → *Double kayak*); anything else fails, so visitors can't pick an option you left out. Without a map: the choice's label or number |
| Lookup | only the contact or account of this rule |

**Fixed values** you type into a rule use one format, whatever the locale: `12.5` for numbers, `2026-03-14` for dates, `true`/`false` for Yes/No.

When a value doesn't fit, the submission becomes *Failed* with a reason such as *"Column Start date expects a date, got 'next Friday'."* Nothing half-done is left behind: either all records are created or none.

![A failed submission with its reason](media/app-failed.png)

## 3. Test it against a real submission

Click **Test against a submission**, pick the test submission and read what would happen: whether the conditions match (✓/✗ per condition), which contact would be found or created, and every column of the main record. Testing never saves anything, and it runs with your own read permissions.

![Test against a submission](media/app-rule-test.png)

## 4. Switch it on

Tick **Switched on** and save. Form Inbox checks the rule against Dataverse first; a rule with errors can't be switched on. A switched-off rule stays fully editable, and you can keep testing it. (Rules have no Activate/Deactivate buttons: an inactive record would be read-only, so *Switched on* is the only switch.) Messages are meant for you, not for developers, for example:

> Form Inbox isn't allowed to use Kayak rentals yet. Ask your admin to add Kayak rental to the role Form Inbox – allowed tables.

The designer also warns when an earlier rule already matches everything this rule matches, so this one would never run.

## Working the inbox

![Submissions](media/app-inbox.png)

The **Needs attention** view lists submissions that are *Needs attention*, *Failed*, or stuck in *New*/*Receiving* for more than 15 minutes.

- **Convert** — runs the rule chosen on the submission, or the first matching rule, with your own permissions. *Send for review* rules convert too: you are the review.
- **Process again** — sends the submission back through the switched-on rules (after you fixed a rule or merged duplicate contacts). It runs with your rights.
- **Mark as spam** — nothing is created; spam becomes eligible for the [deletion job](setup.md#retention-and-the-bulk-delete-job) after 30 days.

After evaluation, open the submission to see which rules ran, why they matched or failed, the outcome and links to any records created.
