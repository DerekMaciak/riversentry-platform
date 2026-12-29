# RiverSentry Platform — agent instructions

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
