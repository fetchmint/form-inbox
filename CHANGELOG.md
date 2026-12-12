# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Fixed

- A contact step that requires a phone number or last name now sends an incomplete match to *Needs attention*. Previously it could link a booking by email alone.

## [0.1.0] - 2026-12-09

### Added

- Relay (Azure Functions, Flex Consumption): website posts with origin check and API posts with key and `Idempotency-Key`; limits enforced while streaming; blob + queue storage before answering; create-only worker with deterministic attachment ids; daily blob sweeper; one alert rule.
- Dataverse solution *Form Inbox*: web forms, submissions, rules; model-driven app with inbox views, rule designer, submission viewer and setup page; security roles Reviewer, Manager and Service.
- Rule engine: conditions, contact and account matching, any main table, attachments, owner; value conversion for ISO and Belgian dates and numbers; validation against metadata and the allowed-tables role.
- Custom APIs `fmint_ConvertSubmission`, `fmint_TestRule`, `fmint_GenerateApiKey`, `fmint_GetSetupStatus`.
- In-app notifications, retention stamps, dashboard.
- Samples: heat-pump service request, kayak rental, API example.

### Upgrade steps

None (first release).
