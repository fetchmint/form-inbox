# Architecture and recovery

![A website or backend posts to the relay. The queue worker delivers the stored payload and files to Dataverse. The New status triggers conversion inside Dataverse.](media/architecture.svg)

## What a receipt means

The [HTTP function](../relay/Intake/IntakeHandler.cs) looks up the web form in Dataverse, normally using a 60-second cache. A website post needs an allowed origin by default. A backend authenticates with the form’s API key. Both paths enforce request and file limits while reading the body. Only direct posts count towards the per-IP and daily caps.

The relay streams files into Blob Storage, writes the fields and metadata to `envelope.json`, then queues a pointer. On the normal path the browser gets a redirect to the configured thank-you page or the backend gets a `202` with the submission ID. The queue decouples filing from the HTTP request. A Dataverse outage can still block intake when the relay needs to fetch form settings.

## Filing a submission

The [queue worker](../relay/Processing/SubmissionWorker.cs) creates the submission in *Receiving* with a create-only Web API call. Each file becomes a note with a [stable ID](../core/DeterministicId.cs) derived from the submission ID and file index. The worker advances *Receiving* to *New* with a row-version check, then removes the raw blobs. Redelivery resumes an incomplete submission and leaves a later status alone.

| Interruption | What happens next |
| --- | --- |
| The client loses the API response | Retry the same payload with the same [idempotency key](api.md). The form ID and key determine the submission ID. The guarantee ends when the submission is deleted. |
| Dataverse is temporarily unavailable | The client retries transient errors and the queue can redeliver the pointer. The [daily sweeper](../relay/Processing/BlobSweeper.cs) also requeues envelopes older than an hour if the submission is missing, still receiving or cannot be checked. |
| Dataverse refuses an attachment | The worker moves the submission to *Needs attention* with a reason. Staff may have to request the file again. |
| Filing remains unresolved for seven days | The sweeper logs `SubmissionGaveUp` once and stops requeueing. Check the [Azure alert](../infra/main.bicep) and investigate while the blobs still exist. The storage policy targets blobs more than 14 days past modification. |

## Conversion and review

A status change to *New* starts the [asynchronous plug-in](../plugin/SubmissionStatusPlugin.cs). It calls `fmint_ConvertSubmission` under the identity that changed the status, normally the relay application user. Manual **Convert** runs under the reviewer’s identity.

1. The [Custom API](../plugin/ConvertSubmissionApi.cs) claims the row using its version. A competing call with a stale version cannot claim it. A completed conversion cannot be reopened.
2. The [C# planner](../core/Engine/Planner.cs) checks conditions in rule order, validates mappings against metadata and allowed tables, resolves contacts and accounts, and converts field values. It talks to Dataverse through [IOrgGateway](../core/IOrgGateway.cs). The [rule test](../plugin/TestRuleApi.cs) evaluates a single draft with the caller’s read permissions and stops before execution.
3. For a conversion, the [executor](../core/Engine/PlanExecutor.cs) writes new records in dependency order, then the converter saves the outcome and record links. The claim, writes and completion share the Custom API transaction. A refused write rolls them back. The asynchronous caller can then mark the submission *Failed* separately.
4. A change to *Converted* triggers a separate job to copy notes to the target. Each copy has its own deterministic ID. A copy failure can leave a converted record without its file. Check the submission outcome and original notes before the [retention job](privacy.md) runs.

The [rule designer](../pcf/RuleDesigner) and [submission viewer](../pcf/SubmissionViewer) run inside the model-driven app. The fixed sequence of steps keeps the preview and conversion paths together. Use a downstream flow for work after the main record exists, such as [team notifications](notifications.md).
