---
name: performance
description: Measure and fix slowness in the River Sentry website and API (Blazor Server, ASP.NET Core, EF Core on Azure SQL, Leaflet maps, Azure App Service). Use when pages or calls are slow, before adding polling, a live read or a list of towers, and before proposing a bigger Azure tier.
---

# Performance

This is flood warning. **Speed never beats truth.** No change may show old, cached or partial state as current,
delay an alarm on screen, or pause reading while a person can see the page.

## Measure first

Do not guess. Take the same numbers before and after, and put both in the pull request.

1. **Deployed, anonymous** (cold, then twice warm): `curl -s -o /dev/null -H 'Accept-Encoding: br, gzip'
   -w "%{http_code} ttfb=%{time_starttransfer} total=%{time_total} bytes=%{size_download}\n" <url>` for `/`,
   `/map`, `/api/devices`, `/api/v1/public/live`. Check `content-encoding` and `cache-control` with `-D -`.
2. **Azure, read only:** plan SKU and CPU and memory percentage, database SKU and `dtu_consumption_percent`,
   `HttpResponseTime` (`az monitor metrics list`; in Git Bash set `MSYS_NO_PATHCONV=1`; retry connection
   resets). Never print app settings or connection strings.
3. **Locally, signed in, with demo data** (700 towers, [docs/demo-data.md](../../../docs/demo-data.md)): run
   both apps from a Release build in the `Testing` environment on a LocalDB database of your own, with
   `Authentication:Test:Enabled`, `Demo:Enabled` and `Admin:FirstAdminEmail` set to a made-up address. Call
   the API with `X-Test-User` and `X-Test-Email`; sign the website in at `/test/sign-in`.
4. **Count, per page and per idle minute:** SQL commands (`Executed DbCommand` in the API log), API requests
   (`Microsoft.AspNetCore.Hosting.Diagnostics` at Information), response bytes, circuit (websocket) bytes and
   DOM elements (Playwright). Open several pages one after another: numbers that keep climbing mean closed
   pages are still working.

## Budgets (700 towers, local machine)

| What | Budget |
|---|---|
| Signed-in page ready, warm | under 1 s |
| One API read | under 200 ms and under 25 SQL commands |
| Any list read, compressed | under 150 KB |
| The read behind the header (every page, every 15 s) | under 20 KB compressed |
| One idle open page | under 250 SQL commands a minute |
| A page whose browser is gone | none |
| Images | at most four times the size they are drawn |

The deployed tier is far slower than a development machine (one shared core, a 5 DTU database), so a local
number just inside budget is not good enough there.

## What to check

**Blazor Server**
- Every timer and `LiveUpdates.Changed` handler checks `LiveCircuit.Connected`, and reads again on
  `LiveCircuit.Reconnected`. A disconnected circuit lives for ten minutes. Hidden tabs keep reading: alarms.
- Unhook events and stop timers in `Dispose`.
- Prerender is off (`Routes.razor`). Turning it on loads every page twice.
- A component on every page must not read a whole list to learn one thing: add a narrow read
  (`/api/v1/live/alarms`).
- Large lists: group, cut with `ShowMore` (most urgent first), `@key` the rows.
- Reads go through `ReadCache` (3 s, per person, dropped on uploads and changes). Add only live reads to it.

**API**
- Tower lists are compressed for clients that ask. Web-to-API calls do not ask: same data centre, scarce CPU.
- `GET /api/devices` and `DeviceDto` are frozen ([AGENTS.md](../../../AGENTS.md)).
- Work done after a request (`await next` then more) still holds that request open.

**EF Core and SQL**
- One query per page of data, never one per row; project only the columns used; `AsNoTracking`.
- Look at `SaveChanges` with many rows: the audit interceptor reads back each changed row it has to record.
- Filter in SQL, not after `ToListAsync`. Long `Contains` lists are slow: drop the filter when it keeps
  everything.
- Index what is filtered and ordered by. Tables that only grow (reports, audit, incidents) decide tomorrow's
  speed; test with history, not a fresh database.
- Writes still go through the context (audit): no `ExecuteUpdate`.
- EF command logging stays at Warning in the deployed API: every statement at Information was 2 MB of log a
  minute on DEV. To count statements locally, start the API with
  `env "Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command=Information" dotnet run ...`.
- Measure demo Load, flood and calm too: a few seconds here is minutes on a 5 DTU database.
- Long lists are drawn a part at a time (`ShowMore`); say what is held back, and say it loudly if it is in alarm.
- Measure with a demo flood playing, and with the default rate limits: 300 calls a minute per signed-in person,
  across all their tabs. Page reloads on uploads go through `ReloadPacer` (rests longer after a slow read).
- Time pages with a Release build: a Debug build on a busy PC reads several times slower than it is.

**Leaflet maps (~700 towers)**
- Pins are grouped (`mapClusters.js`); redraw only what changed, and do not send unchanged markers.
- The released store app gets every pin; do not change what it draws.

**Azure**
- Free: Always On, HTTP/2, WebSockets (always on for Linux), health checks. Check before assuming.
- Cold start: a deployment restarts the app; the first requests pay for startup and migration.
- Anything that costs money is the owner's decision. Report the price (Azure Retail Prices API), which
  measured limit it lifts and the gain expected. Never touch production without being asked.
