# Privacy

Form Inbox records what was submitted and what it became. You decide the legal basis and the retention; this page explains the tools.

## What is stored

See the table in [security.md](security.md#data-flow-and-where-personal-data-lives). The worker removes raw data from Azure Storage after filing. Dataverse submissions remain until a deletion job removes them. The records a rule creates follow your own policy. Visitor IP addresses are only used, as a salted hash, for rate limiting; they never reach Dataverse.

## Retention

The plug-in stamps **Delete after** when a submission reaches a final status: Spam after **30 days**, Converted after **90 days**, Failed and Needs attention after **180 days**. One recurring bulk-delete job removes rows past their date ([setup](setup.md#retention-and-the-bulk-delete-job)). Deleting a Submission deletes its attachment notes; copies on created records stay with those records.

## Erasure requests

1. **Find the submissions.** Form Inbox app → Submissions → *All* view → search or filter on **Sender email**, or open the contact and look at its related Submissions (the **Contact** lookup is set when a rule found or created the contact).
2. **Delete them** (select → Delete). This removes the payload, the trace and the attachments stored on the submission.
3. **Handle the created records** (contact, case, booking, copied notes) under your own policy, like any other CRM data.
4. Check Azure Storage for outstanding raw copies. Its lifecycle rule targets blobs more than 14 days past modification. Check any additional logging and exports you configured.

## Auditing

Turn on standard Dataverse auditing if you need a history of who changed a submission: Power Platform admin center → environment → **Settings** → **Audit settings** → *Start auditing*, then in make.powerapps.com → Tables → **Submission** → Properties → *Audit changes to its data*. Column-level auditing for *Status* is usually enough.

## Consent

- **Answering a request** (a booking, a quote, a support question) usually needs no consent checkbox: you process the data to do what the person asked.
- **Marketing** needs a separate, **unticked** checkbox, e.g. `newsletter`. Map it in the rule — for example to the contact's *Do not allow Bulk Emails* with **Invert** switched on, so a tick means "may receive bulk email". An unticked checkbox isn't sent by browsers, so it stays "do not".
- Add an optional hidden field such as `consent_version` with the version of your privacy text. The Submission keeps both fields with its received-on timestamp, so you can show what someone agreed to and when.

Form Inbox records; you decide the legal basis.
