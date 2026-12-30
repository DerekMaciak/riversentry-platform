# RiverSentry Platform — agent instructions

## Goals and owner decisions

Read `../riversentry-firmware/docs/project-goals-and-decisions.md` (the newest decisions and the
map of unmerged branches across all three repositories) before planning a change. A wet tower
sounding comes before everything else.

## Mobile app compatibility (active constraint)

The mobile app in the App Store / Play Store calls the production API and website directly.
Changes to `RiverSentry.Api`, `RiverSentry.Web`, `RiverSentry.UI.Shared` or `RiverSentry.Contracts`
must not break what that build uses. The full contract is in
[docs/mobile-app-compatibility.md](docs/mobile-app-compatibility.md). Read it before changing any of these:

- `GET /api/devices` or `DeviceDto` / the `DeviceState` enum
- the `/alerts`, `/device/{id}`, `/` or `/devices` pages, or `?shell=mobile` handling
- the `app://` bridge URLs

Prefer additive changes: new routes, new DTO fields, `/api/v2/...`.

## Start here

Requirements and current state: [docs/requirements.md](docs/requirements.md). Plan: [docs/implementation-plan.md](docs/implementation-plan.md).

## Database

- `SeedData.cs` is applied at startup by `DatabaseSeeder`; changing seed data needs no migration. Records a
  person edited or deleted are skipped. Never add `HasData` back: a generated migration would overwrite edits.
- Every change saved through `RiverSentryDbContext` is audited. Do not use `ExecuteUpdate`/`ExecuteDelete` or raw
  SQL for writes: they skip the audit.
- Anonymous routes return only publicly visible devices (`Device.IsPubliclyVisible`). Keep it so for new routes.
- Signed-in access is worked out only by `IAccessQuery`, and decided only by `PermissionService`.
- Licensed clients (`/api/licensed`) see only what `LicensedViews` allows: never private or simulated towers,
  never phone details, never old health as current. Their routes only read. [docs/licensed-api.md](docs/licensed-api.md).
- No route may accept an anonymous write. `/api/v1` controllers derive from `V1Controller`.
- Never show a tower as fine from old or missing data: use `ReportedState`.
