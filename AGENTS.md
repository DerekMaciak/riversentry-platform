# RiverSentry Platform — agent instructions

Performance work, new polling, live reads and tower lists follow `.claude/skills/performance/SKILL.md`: measure first, and never trade truthful alarm state for speed.

UI work follows `.claude/skills/ui-standard/SKILL.md`: shared controls, no duplicated UI code (audit: `docs/ui-audit.md`).

Screens must work from a 320px phone to a wide desktop. **No screen change is done until the responsive sweep
passes and its pictures have been looked at**: [.claude/skills/ui-testing](.claude/skills/ui-testing/SKILL.md).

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
  person edited or deleted are skipped. Names in it are invented; never put a real camp, business or person
  in the repository. Positions and heights are invented too. Only a development
  system changes the name, position or heights of a row it already has. Never add `HasData` back: a generated migration would overwrite edits.
- Every change saved through `RiverSentryDbContext` is audited. Do not use `ExecuteUpdate`/`ExecuteDelete` or raw
  SQL for writes: they skip the audit.
- Anonymous routes return only publicly visible devices (`Device.IsPubliclyVisible`). Keep it so for new routes.
- Signed-in access is worked out only by `IAccessQuery`, and decided only by `PermissionService`.
- Licensed clients (`/api/licensed`) see only what `LicensedViews` allows: never private or simulated towers,
  never phone details, never old health as current. Their routes only read. [docs/licensed-api.md](docs/licensed-api.md).
- No route may accept an anonymous write. `/api/v1` controllers derive from `V1Controller`.
- Never show a tower as fine from old or missing data: use `ReportedState`.

## Accessibility

Target: WCAG 2.2 AA. Read [.claude/skills/accessibility](.claude/skills/accessibility/SKILL.md) before changing any screen;
state per screen is in [docs/accessibility-status.md](docs/accessibility-status.md). Claim no compliance without a manual audit.

## Self-reporting

Errors logged at Error level become issues for River Sentry administrators ([docs/self-reporting.md](docs/self-reporting.md)).
Log with message templates and never put personal data, secrets or chat text into a message or exception. A new service
calls `AddRiverSentryDiagnostics`. Logging must never block or delay a request or an alarm.
