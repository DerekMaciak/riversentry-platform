# Implementation plan

Started 2026-12-29. Designs: [accounts-and-access-design.md](accounts-and-access-design.md) and,
in the firmware repo, `docs/alarm-event-mesh-design.md`.

## Rules for every phase

1. Work on `dev` only. Never merge or push to `main`, never deploy production.
2. The store app contract ([mobile-app-compatibility.md](mobile-app-compatibility.md)) holds.
   Its tests must pass after every phase.
3. Database changes only add. No dropping or renaming of existing tables or columns.
4. No secrets in the repository or in logs. No new paid Azure resources.
5. A phase is done when the solution builds, all tests pass, the work is committed and pushed to
   `dev`, and the dev site still answers.
6. What cannot be verified is listed as not verified, never as done.

## Phases

| # | Phase | Done when | Status |
|---|---|---|---|
| 0 | **Test foundation.** API integration tests on a real SQL Server (LocalDB here, a service container in GitHub). Playwright browser tests (.NET) at phone, tablet and desktop sizes. Tests that pin the store app contract as it behaves today. Dev workflow runs them. | contract and smoke tests pass | done 2026-12-29: passing on LocalDB with Edge and in the dev workflow |
| 1 | **Database foundation.** Stop startup seeding overwriting edits. Audit records (who, what, old, new, when), temporal tables, areas, area-family links, access grants, device types with capabilities, private residential devices. | migration applies to an existing database; audit tests pass | done 2026-12-29: 189 tests pass locally, the dev workflow passed and the dev site answers. See notes below |
| 2 | **Sign-in and permissions in the API.** Token validation from configuration (Entra). One authorization service. `/api/v1` for me, towers, areas, families, grants, device types, maintenance, audit. Refused attempts audited. First admin from configuration. Rate limits. Account deletion. | every role and scope combination tested; no anonymous write | done 2026-12-29, except signing in with a real Entra token (needs a person). See notes below |
| 3 | **Website.** Sign-in and out, responsive layout, command center, tower health, areas, users and grants, device types, maintenance, audit log. All pages usable with `?shell=mobile`. | Playwright passes at all sizes, signed out and per role | done 2026-12-29, except a real Entra sign-in and the store app on a phone (need a person). See notes below |
| 4 | **Tower ingest and events.** Per-tower keys, idempotent event and health upload with receipts, incidents and cause, "unknown" when stale, live updates. | duplicate, out-of-order and gap tests pass; a simulated chain shows on screen | done 2026-12-29 against a local API with simulated towers; no real tower uploads yet. See notes below |
| 5 | **Licensed API.** Clients, hashed keys, scopes, limits, expiry, revoke, polling and signed webhooks with retry. Admin screens. | a client sees only what it was granted | done 2026-12-29 against local tests; no real customer or receiver has used it. See notes below |
| 6 | **Platform mobile app.** Every website page reachable in the app; development build points at dev. Store build settings unchanged. | the Windows or Android target builds | done 2026-12-29: Android and Windows build; Android checked on an emulator against DEV. A real sign-in, iOS and a physical phone not tried. See notes below |
| 7 | **Firmware groundwork** (branch `claude/alarm-incidents`, not merged, not flashed). Host test for a cleared alarm going off again; event log module with host tests. | host tests run and their results are recorded | not started |

## Phase 1 notes (for later phases)

- A person's edit marks the whole record (`ManuallyEditedAt`); seeding then skips it. A maintenance relocation counts.
  There is no way yet to hand a record back to seeding.
- Phase 2 must supply `ICurrentActor` for signed-in users, call `IAuditLog.RecordRefusedAsync`, use `IAccessQuery`,
  and keep private devices out of any public view (including maintenance history).
- Area grants are view-only on private devices (`AccessRules`); the owner has not confirmed this.
- A family with no devices at all is still listed publicly; decide before residential families can be created.
- Device type capabilities (owner, 2026-12-29 and 2026-12-30): RS-1B, RG-1A, CT-1A, CT-1B and EW-1A are
  set; RS-1A and CS-1A are undefined, as is cellular for RG-1A. Cellular is optional wherever a type has it. No images are linked yet.
- Phase 4: state reports on `Devices` will add a temporal history row each time.

## Phase 2 notes (for later phases)

- Routes are under `/api/v1`: `me` (GET, DELETE), `towers`, `areas`, `families`, `grants`, `users`,
  `device-types`, `maintenance`, `public/maintenance`, `audit`. New controllers derive from `V1Controller`
  and ask `PermissionService`; a test lists every route and fails if a write accepts an anonymous caller.
- Settings (app settings on Azure, never in `appsettings.json`, so production cannot pick up the dev tenant):
  `Authentication__Entra__TenantId`, `__ClientId`, `__TrustLocalAccountEmail`, `Admin__FirstAdminEmail`,
  `RateLimits__SignedInPerMinute` (300), `RateLimits__AnonymousPerMinute` (60). Without them nobody can sign in.
- The test identity is `Authentication:Test:Enabled` with `X-Test-User` / `X-Test-Email` headers. The API and
  website refuse to start with it outside `Testing`.
- The first River Sentry administrator is the configured address, verified by the token, and only while
  there is no administrator.
- `TrustLocalAccountEmail` trusts the `email` claim of accounts local to the tenant, because External ID's
  email sign-up proves the address. Turn it off if local accounts are ever made another way.
- Account deletion empties our row and revokes access. **The Entra sign-in account is not deleted** (it needs a
  Graph application permission); signing in again makes a new account with no access.
- Publishing or hiding a tower needs a direct Owner grant (or River Sentry). Device type edits can never turn
  off water sensor, lights, speaker, battery or charger once a type has them.
- Families made through the API are not listed publicly until they have a public tower.
- `GET /api/devices`, the website and `/api/v1` show the same state. RS-1A (no software) is Armed; a
  reporting tower never heard from is Unknown (owner decision, 2026-12-29).
- Not done: multi-factor for privileged roles other than tower keys (built, off on DEV:
  [tower-identity.md](tower-identity.md)), account linking, subscriptions under `/me`.
- Before phase 3, `riversentry-web-dev` was given `Authentication__Entra__TenantId`, `__ClientId` (the web app
  registration) and `__ClientSecret` (created 2026-12-29, expires after one year).

## Phase 3 notes

- Pages live in `src/RiverSentry.Web/Components/Pages`. They read and change data only through the API
  (`Services/PlatformApi.cs`), with the signed-in user's token. Tokens stay on the web server.
- Settings on `riversentry-web-dev`: `Authentication__Entra__TenantId`, `__ClientId`, `__ClientSecret`,
  `__ApiClientId` (the API's app registration, for the `access_as_user` scope) and `Api__BaseUrl`.
  Without them the site works signed out and says sign-in is not set up.
- **Inside the released store app (`?shell=mobile`) there is no sign-in**: the app cannot do an external
  sign-in in its WebView. The site says so and shows the public pages. No link with `/device/` is rendered there.
- New API reads: `GET /api/v1/towers/{id}/status`, `GET /api/v1/users/{id}` and `/{id}/grants`, and an
  `action` filter on `GET /api/v1/audit`.
- A tower's state is shown only when reported in the last 30 minutes; otherwise Unknown. An alarm is never
  cleared by age: it stays, marked "current state not known".
- Website tokens and sign-out revocations are held in memory: a restart or a second instance signs people out.
- Screenshots: set `RIVERSENTRY_E2E_SCREENSHOTS` to a folder outside the repository.

Differences from the UX design: fleet-wide fault counts, incidents, multi-factor and API clients are not
shown (the API has no data for them yet). Sensor and power readings of public towers stay visible to
everyone, as the public API already sends them.

Not verified: a real Entra sign-in, sign-up, reset and sign-out (needs a person); the pages inside the store
app on a real phone; iOS and Safari; a screen reader.

Needs the owner: whether the public may see health readings; whether 30 minutes is the right limit for
"unknown"; a store release if people are to sign in inside the app.

## Phase 4 notes

- Wire contract: [tower-ingest-api.md](tower-ingest-api.md). Codec in `RiverSentry.Contracts/Ingest`,
  processing in `RiverSentry.Infrastructure/Ingest`, simulator in `tools/TowerSimulator`.
- A gateway's key is trusted for its own tower and its family. Records are **not signed by the origin
  tower** (the mesh design asks for that; it needs a per-tower secret or signature in firmware).
- Ingest does not create the old `AlertEvent` rows, so the store app's alert routes and push are unchanged.
  Website alarms from towers come from incidents (`/api/v1/live`, `/api/v1/public/live`).
- On the old routes, a reporting tower goes Unknown after 30 minutes of silence, and is Unknown before its
  first report. RS-1A is always Armed. A disarmed tower is Unknown there; the website says "Disarmed".
- Simulated towers: app setting `Simulation__KeyHashes` on the dev API creates them (private); removing it
  deletes them. Never set it in production.
- `POST /api/v1/towers` registers a tower (River Sentry administrators); only simulated towers can be deleted.

Not verified: any real tower upload (firmware has no event upload and needs a log id); load from a large
family; the live connection across more than one API instance (it needs a SignalR backplane); the new
screens signed in on DEV, on a real phone or in the store app.

Not built: silence notification, push for tower alarms, retention limits for events and phone details.

Needs the owner: whether origin signatures are required before towers in service upload; whether tower
alarms should reach the store app's alert list and push; privacy policy wording for phone details
(name, phone, install id, location) and how long to keep them.

## Phase 5 notes

- Customer contract: [licensed-api.md](licensed-api.md). Routes under `/api/licensed/v1` (reads only, API key);
  administration under `/api/v1/api-clients` and the website's `/api-clients` (River Sentry administrators).
- What a client may see is decided only in `LicensedViews`: public, not simulated, in an active family granted
  directly or through an active area. Private and simulated towers cannot be granted at all. So simulator data
  on DEV does not show in the licensed API.
- The event feed (`LicensedEvents`) is written by ingest in the same save as the incident change. The cursor is
  the row version, read only below `MIN_ACTIVE_ROWVERSION()`, so a slow save delays events but none is skipped.
- Webhooks: sent by a background loop in the API. No redirects, no proxy, and the address is resolved and
  checked again at every connection. Signing secrets are encrypted with ASP.NET data protection keys kept on
  the App Service's `/home`; if they are lost, webhooks turn off and must be added again.
- The delivery loop looks every 10 seconds only while a webhook is on; otherwise it waits for an upload or a
  webhook change (at most an hour), so it does not keep the database awake.
- A background loop per instance: with more than one API instance a delivery is claimed by a two-minute lease
  only, so duplicates become more likely (customers are told to expect them).
- Not built: editing a client's permissions (revoke and create instead), customers managing their own
  webhooks, a test delivery button, retention limits for events and delivery logs, billing or plan checks,
  licence terms.

Not verified: a delivery to a real receiver over the internet; that the data protection keys survive a
deployment on App Service; load; the screens signed in on DEV or on a real phone.

Needs the owner: licence terms and pricing; whether a customer may ever see a private (residential) tower with
its owner's consent; whether public towers' health is part of the paid licence (the public website shows it
free today); how long to keep events and delivery logs.

## Phase 6 notes

- [platform-app.md](platform-app.md) says how to build the two apps and how sign-in works. The default
  build is still the released app; `RsFlavor=Dev` is the DEV app, `RsPlatformUi=true` the new screens against
  production.
- The design's "one-time code" hand-off is `/auth/app/code` and `/auth/app/open` on the website. Codes are
  held in the instance's memory, so more than one website instance would need a shared store.
- The sign-out of an app session ends the website cookie and then asks the app to forget its account; the
  Entra session in the phone's browser is not ended (the next sign-in offers account selection).
- On Android, a network failure throws `WebException`, not `HttpRequestException`: catch accordingly in the app.
- `deploy.yml` now runs the integration and browser tests; it has not been triggered.

Not verified: a sign-in with a real Entra account and everything behind it; iOS (never compiled); a physical
phone; the Windows app's screens; a store release; real push alarms (the app only has the two test buttons).

Needs the owner: whether and when the store release uses `RsPlatformUi`; the production sign-in tenant and
registration; a Windows redirect (`http://localhost`) if sign-in is wanted there; an iOS provisioning profile
for the DEV id and keychain sharing; restrictions on the Google Maps key.

The released app's native map reads tower state once at start and shows the stored state, so a tower that
never reported can show as armed. The new screens do not; the released app is unchanged.

## Dev startup failures (2026-12-29)

`ContainerStartupFailure` on `riversentry-api-dev`: App Service gave up before the API was listening. From the
container logs: on the shared B1 plan the platform's own start-up (certificate update) took 26 to over 110
seconds, and the API then took up to 140 seconds more, mostly retrying the database (first login "connection
reset by peer", then the managed identity token request timing out, then success). Good starts needed up to
218 of the 230 second limit; at 20:51 UTC the platform part alone used it up and the API never ran.

Fixed by the app setting `WEBSITES_CONTAINER_START_TIME_LIMIT=600` on both dev apps (set by hand; it is not in
the workflow). The first
start after phase 5 (it applied a migration) took 311 seconds and succeeded, so the old limit would have
failed it. A deploy still leaves dev answering 502 for about five minutes. Not known: why the first database login is reset and the token request slow (most likely the
small plan being busy while both apps restart, not proven); one segmentation fault of the API process at
15:46 UTC (no dump kept). Production was not looked at or changed.

## Tower identity (platform side)

Phase 1 of the firmware repository's `tower-identity-design.md`; what it does and what it leaves out is in
[tower-identity.md](tower-identity.md). One additive migration (`TowerIdentity`). Not verified: any real tower
or controller; the screens signed in on DEV or on a real phone. Multi-factor sign-in for register and revoke
is not enforced.

## Central monitor, events and notifications

Built; see [monitoring.md](monitoring.md). Push and e-mail need the owner (listed there).

## Testing sign-in before Entra is set up

Tests and local runs may use a test identity. It is allowed only when the environment is
`Testing`; the API and website must refuse to start if it is enabled anywhere else. On Azure,
sign-in stays unavailable until Entra is configured, and protected pages and routes refuse.

## Needs the owner (not done by agents)

| Item | Why |
|---|---|
| `az login` to the dev tenant, then app registrations and sign-up flow | interactive sign-in and tenant settings |
| Google and Apple developer registrations | accounts and secrets |
| Releasing to production | your decision |
| Billing (Stripe) and plan enforcement | needs an account and decisions |
| Push notifications and a store release | Apple and Google credentials |
| Remote activation of towers | life-safety feature; needs firmware support and your design review |
| Firmware relay, flashing and radio tests; controller phone details | needs hardware |
| Voltage check against a meter | needs hardware |
