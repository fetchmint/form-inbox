# Fetchmint Form Inbox

A kayak rental desk takes bookings through its website. Staff retype names and dates into Dynamics 365, look up returning customers and attach each PDF to the right rental. They want to keep their form and spend their time on requests that need a decision.

**Form Inbox turns website submissions into Microsoft Dataverse records.** The bookings team can change the rules in Dynamics 365, test them on a previous submission and see why a request went through or stopped.

![Sofie requests a double kayak. Form Inbox creates a contact and rental, copies the PDF to the rental and shows how a second booking would reuse the contact. Another request fails on 31 February.](docs/media/demo-submit.gif)

[Watch the 32-second walkthrough (MP4)](docs/media/demo.mp4) · [Open the submission](docs/media/app-submission-viewer.png) · [See the rental](docs/media/app-kayak-rental.png) · [Try the samples](samples/README.md)

## A booking for two

Sofie chooses a double kayak for 18 April. The [Dutch form](samples/kayak/index.html) sends `18/04/2026`, `double`, two people and `booking.pdf`. The [booking rule](samples/kayak/rules.json) reads the Belgian date, maps the kayak type to a Dataverse choice and links the rental to Sofie’s contact. Staff can open the PDF on the rental timeline.

- **Sofie books again.** The [rule preview](docs/media/app-rule-test.png) now finds her contact. It would create just the rental. Values from a public form never overwrite an existing contact.
- **Two contacts share an email address.** The request waits in *Needs attention*. Staff can resolve the duplicate and process the submission again.
- **Someone enters 31 February.** The [failed submission](docs/media/app-failed.png) shows the original value and the column that rejected it. Neither a contact nor a rental is created.

The walkthrough pairs the local form with screenshots from a Dynamics 365 test environment. The rental table belongs to the sample business. The same relay also handles a [heat pump service request](samples/heat-pump/rules.json) that creates a Customer Service case and copies a photo to it.

## Architecture

![An Azure Function checks posts and stores fields and files before replying. A queue worker writes the submission and notes to Dataverse. An asynchronous plug-in starts conversion, and staff see the result in Form Inbox.](docs/media/architecture.svg)

The website posts to `/f/{formKey}`. A backend can use the [same endpoint with an API key](docs/api.md). The [Azure Functions relay](relay/Intake/IntakeHandler.cs) runs on .NET 10 under a managed identity. The [model-driven app](solution/src/AppModules/fmint_FormInbox) hosts [React controls](pcf) for editing rules, reviewing submissions and checking setup.

| Decision | Consequence |
| --- | --- |
| Store the request before converting it | The visitor gets a receipt while processing continues. A [queue worker](relay/Processing/SubmissionWorker.cs) can retry a Dataverse write using the same submission and attachment IDs. A receipt alone cannot confirm a booking. |
| Use the [same planner](core/Engine/Planner.cs) for previews and conversion | A manager can try a draft without writing records. Results depend on the contacts and permissions visible at the time. The first matching active rule wins during automatic processing. |
| [Claim the submission](plugin/SubmissionStore.cs) by row version and commit the records together | Two reviewers can click **Convert** without creating two rentals for the same submission. Separate form posts are separate requests. |
| [Copy files after conversion](plugin/SubmissionStatusPlugin.cs) | File copies stay outside the transaction. If Dataverse refuses a copy, the rental remains and the submission outcome names the affected file. |

[Architecture and recovery](docs/architecture.md) · [Rule designer](docs/rules.md) · [Dashboard and notifications](docs/notifications.md)

## Run the sample workflows locally

With the .NET 10 SDK and Docker Compose, run these commands from the repository root. No Azure subscription or Dynamics sign-in is needed.

```sh
docker compose up -d
dotnet test --project tests/FormInbox.Relay.Tests --filter-class FormInbox.Relay.Tests.SampleFormsTests
docker compose down
```

The [five sample checks](tests/FormInbox.Relay.Tests/SampleFormsTests.cs) exercise a booking with a PDF, spam, an impossible date, a service case and a returning customer. They use the actual form field names and JSON rules, Azurite for local Azure Storage and an in-memory substitute for Dataverse. The PDF check verifies the intended copy target. The [timeline screenshot](docs/media/app-kayak-rental.png) shows the actual copy in Dynamics.

[Worker tests](tests/FormInbox.Relay.Tests/WorkerTests.cs) cover redelivery and outages. [Conversion tests](tests/FormInbox.Core.Tests/ConverterTests.cs) cover repeat clicks, a stale claim and incomplete contact matches. Run the latter without Docker using `dotnet test --project tests/FormInbox.Core.Tests`.

The [development guide](docs/development.md) covers the local controls harness, full test suite and solution build.

**Previous environment test (9 December 2026).** Both samples ran on Dynamics 365 Customer Service. That pass also covered simultaneous conversions and the Azure Flex Consumption relay running under its managed identity. See the [changelog](CHANGELOG.md) for subsequent changes.

## Install in your environment

Follow the [setup guide](docs/setup.md) to import the [v0.1.0 managed solution](https://github.com/fetchmint/form-inbox/releases/tag/v0.1.0), deploy the matching relay, grant access to the target tables and check the [Setup page](docs/media/app-setup.png). You need a Dataverse administrator and Azure rights to create resources and role assignments.

[![Deploy the v0.1.0 relay to Azure](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Ffetchmint%2Fform-inbox%2Fv0.1.0%2Finfra%2Fazuredeploy.json)

## Before going live

- **Scope.** Bring your own form. A rule can link or create a contact and account and create one main record. Availability checks and confirmation emails belong to your booking system or a follow-up flow.
- **Access.** Managers can configure automatic writes within the service identity’s [allowed tables](docs/security.md). Manual conversion uses the reviewer’s rights. On v0.1.0, add a *not empty* condition for any [second contact matching field](docs/rules.md) to prevent a fallback to email alone.
- **Public uploads.** Origin checks and rate limits reduce casual abuse. Anyone can claim an email address. Files undergo type and size checks without malware scanning. Use your own backend for additional verification.
- **Retention.** Configure the [recurring deletion job](docs/setup.md#retention-and-the-bulk-delete-job). Expiry dates tell the job which submissions to remove. Created records and copied notes follow your [CRM retention policy](docs/privacy.md).
- **Licensing.** Staff need the appropriate Dynamics 365 or Power Apps licences. The application user consumes tenant API capacity. Check the [Microsoft licensing guide](https://go.microsoft.com/fwlink/?linkid=2085130), including multiplexing rules.

[MIT licence](LICENSE) · [Report a security issue](SECURITY.md) · [Project issues](https://github.com/fetchmint/form-inbox/issues)

Fetchmint provides Dynamics 365 and Power Platform consulting. Community support is best effort. This project is independent of Microsoft.
