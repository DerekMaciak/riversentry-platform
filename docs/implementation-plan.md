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
| 1 | **Database foundation.** Stop startup seeding overwriting edits. Audit records (who, what, old, new, when), temporal tables, areas, area-family links, access grants, device types with capabilities, private residential devices. | migration applies to an existing database; audit tests pass | not started |
| 2 | **Sign-in and permissions in the API.** Token validation from configuration (Entra). One authorization service. `/api/v1` for me, towers, areas, families, grants, device types, maintenance, audit. Refused attempts audited. First admin from configuration. Rate limits. Account deletion. | every role and scope combination tested; no anonymous write | not started |
| 3 | **Website.** Sign-in and out, responsive layout, command center, tower health, areas, users and grants, device types, maintenance, audit log. All pages usable with `?shell=mobile`. | Playwright passes at all sizes, signed out and per role | not started |
| 4 | **Tower ingest and events.** Per-tower keys, idempotent event and health upload with receipts, incidents and cause, "unknown" when stale, live updates. | duplicate, out-of-order and gap tests pass; a simulated chain shows on screen | not started |
| 5 | **Licensed API.** Clients, hashed keys, scopes, limits, expiry, revoke, polling and signed webhooks with retry. Admin screens. | a client sees only what it was granted | not started |
| 6 | **Platform mobile app.** Every website page reachable in the app; development build points at dev. Store build settings unchanged. | the Windows or Android target builds | not started |
| 7 | **Firmware groundwork** (branch `claude/alarm-incidents`, not merged, not flashed). Host test for a cleared alarm going off again; event log module with host tests. | host tests run and their results are recorded | not started |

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
