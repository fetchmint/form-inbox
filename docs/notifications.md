# Notifications

## In-app notifications (built in)

When a submission lands in **Needs attention** or **Failed**, the plug-in creates an in-app notification for every member of the web form's **Notify team**, with a link to the submission.

To turn it on:

1. Enable in-app notifications for the app: make.powerapps.com → Apps → **Form Inbox** → Edit → **Settings** → **Features** → *In-app notifications* → On → Save and Publish. (Do the same for any other app where people should see them.)
2. Create or pick a team with the people who work the inbox, and set it as **Notify team** on the web form.

Notifications appear in the bell icon of model-driven apps and expire after the platform default (14 days).

## Email or Teams (a flow recipe)

For email or Teams alerts, use a cloud flow — no code:

1. make.powerapps.com → **Flows** → **New** → *Automated cloud flow*.
2. Trigger: **When a row is added, modified or deleted** (Dataverse). Change type *Modified*, table *Submissions*, scope *Organization*, **Select columns** `fmint_status`, **Filter rows** `fmint_status eq 614420004 or fmint_status eq 614420006` (Needs attention, Failed).
3. Action: **Send an email (V2)** (Office 365 Outlook) or **Post message in a chat or channel** (Teams). Subject: `Form Inbox: @{triggerOutputs()?['body/fmint_name']}`; body: the **Outcome** column and a link `https://<org>.crm4.dynamics.com/main.aspx?pagetype=entityrecord&etn=fmint_submission&id=@{triggerOutputs()?['body/fmint_submissionid']}`.
4. Save and test with a submission that no rule matches.

## Notifications about created records

Records created by a rule are ordinary Dataverse records: your existing notifications, assignment rules, flows and dashboards for leads, cases or your own tables apply to them unchanged.

## Dashboard

![Form Inbox dashboard](media/app-dashboard.png)

The solution ships a **Form Inbox** dashboard: submissions per day by status (last 30 days), submissions per web form, this week's totals and the *Needs attention* list. To show these charts in your own app or a Dynamics dashboard: edit the dashboard → **Chart** → table *Submissions* → pick *Submissions per day by status* or *Submissions per web form*.
