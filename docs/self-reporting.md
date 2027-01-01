# Self-reporting, issues and user reports

Development only so far. Tower equipment faults are **not** here: they belong to tower monitoring.

## What happens

- Every answer from the API and website carries `X-Reference`: the start of the request's trace id
  (`operation_Id` in Application Insights). Error messages show it, with **Report a problem**.
- Every logged error (`RiverSentry.Diagnostics`) is scrubbed, queued and sent to the **Issues** list:
  the API writes its own to the database; the website posts to `POST /api/v1/diagnostics/errors`.
- The queue is bounded and drops when full. Sending is in the background and retried. Logging never
  blocks a request or an alarm.
- The same error is one issue (service, type, place, our stack frames). A **Fixed** issue that happens
  again becomes **New**. New or reopened **Critical** and **High** issues put a notice on every
  administrator's screen.
- Severity is guessed from where it failed (critical: alarms, ingest, notifications, database, site not
  reachable; high: commands, sign-in; else normal). An administrator can change it.
- Signed-in people can **Report a problem** or **Suggest an improvement** (`/report`). They see their own
  and the reply; administrators see all on `/issues`. Limits: 2,000 characters, 5 an hour, 20 a day.
  No attachments, no voting.

## What is removed

No request bodies, headers, query strings or SQL text are recorded. Messages are scrubbed of tokens,
passwords, keys, codes, e-mail addresses, phone numbers, IP addresses, positions, ids, long numbers and
quoted values; values logged under names such as email, name, content or prompt are replaced. Only
warnings and errors go to Application Insights. The scrubber **cannot recognise a person's name written as
ordinary words**, so never log one. A person's report is stored as written (administrators read it),
kept out of the audit log, and scrubbed in **Copy for Claude**.

## Settings

| Setting | Where | Without it |
|---|---|---|
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | each service | nothing goes to Application Insights |
| `Diagnostics__ReportKey` (same secret) | API and website | website errors are not listed on Issues |

Another service (the assistant): reference `RiverSentry.Diagnostics`, call
`builder.AddRiverSentryDiagnostics("assistant")`, register `ApiErrorSink` and its `diagnostics` HTTP client
(see the website's `Program.cs`), set both settings. Phone apps later post the same `ErrorBatchDto` through
the API with their user's sign-in; a key must not be put in an app.

Dev resources (`rg-riversentry-dev`, South Central US): workspace `riversentry-logs-dev` (30 days, 0.2 GB a
day cap) and Application Insights `riversentry-insights-dev`. At the cap, Azure stops taking telemetry until
the next day; the Issues list is not affected.

## What cannot be self-reported

- **Database down:** errors wait in memory (up to 200 kinds) and are lost if the process restarts. The
  Issues page itself does not open. Application Insights still receives them.
- **API down:** the website holds its errors the same way.
- **Website and API both down, or Azure unreachable:** nothing is sent by us at all.
- **A wrong tower status that causes no error** is only found by a person: report it and raise the severity.
- **E-mail or text notice of issues does not exist.** The notice is on screen only.

## Proposed, not created: an outside availability alert

A Standard availability test of `/health` on the website and the API, with a metric alert and an e-mail
action group. At the retail price of $0.00056 a test run (South Central US, read 2027-01-01): every 5 minutes
from 3 places is about $14.50 a month for each address, about $29 for both (5 places: about $48). The alert
rule is $0.10 a month after the first 10 monitored series. Needs the owner's yes and an e-mail address.
