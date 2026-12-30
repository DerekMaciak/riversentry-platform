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
