# River Sentry requirements and handoff

Recorded from the owner's chat on 2026-12-29. **Read this first in a new session.** Designs and
status: [implementation-plan.md](implementation-plan.md),
[accounts-and-access-design.md](accounts-and-access-design.md),
[mobile-app-compatibility.md](mobile-app-compatibility.md), and in `riversentry-firmware`,
`docs/alarm-event-mesh-design.md`.

This is life-safety equipment: never show success, "healthy" or "all clear" that was not measured.

## Repositories

`riversentry-firmware` (towers), `riversentry-controller` (technician/owner phone app, Bluetooth),
`riversentry-platform` (API, website, store mobile app).

## Environments and releases

- Keep the current Azure environment as production; do not disturb the store app or the web pages
  it uses.
- `dev` deploys automatically to the dev environment. Production deploys only when the owner runs
  the workflow by hand.

## Platform

- Everything lives in the API; the website, mobile apps and licensed customers call the same API.
- Every website feature is reachable from the platform mobile app. Screens are responsive.
- A new tower is public only once registered; existing towers stay public. RS-1A has no software, is armed and
  is shown so until replaced by a registered RS-1B; a reporting tower never heard from is Unknown.
- A tower that does not report is shown as a grey "Armed, not monitored" (owner, 2027-01-01): never green, and
  never counted as confirmed armed. One rule: `TowerStatus.Unmonitored`. The released store app and
  `GET /api/devices` are unchanged.
- Changing a tower key needs a second sign-in step, and administrators are told on screen.
  "Unverified" labels are for staff and owners only. ([tower-identity.md](tower-identity.md))
- Public content needs no sign-in; other content does. Sign-up, sign-in, forgot and reset password.
- Sign-in: Microsoft Entra External ID; email/password, Google, Apple; Facebook optional.
- Anyone can sign up as a user; admins elevate people to River Sentry admin or owner.
- Any combination of access: areas (for example Kerr County) contain families; a family can be in
  several areas; a user can be granted any mix of areas and families.
- Health and alarm APIs may be licensed to customers.
- Full auditing: who changed what and when, including SQL auditing.
- Database: Azure SQL Database.
- GUID keys.
- Tests with every change, including Playwright UI tests.

## Plans (see [assets/plans-feature-comparison.jpg](assets/plans-feature-comparison.jpg); proposal)

| Feature | Community (free; public, visitors) | Personal Alerts ($2.99/month; families, property owners) | Enterprise ($99/month, up to 5 towers; camps, RV parks) |
|---|---|---|---|
| Tower map, tower status, activation status, equipment maintenance history | yes | yes | yes |
| Alert subscriptions, multiple locations, push notifications | no | yes | yes |
| Manual activation for drills and non-flood emergencies, drill history and reporting | no | no | yes |
| Multiple administrators, individual tower monitoring | no | no | yes |
| Battery/charging health, communication/sensor health, remote diagnostics | no | no | yes |

Maintenance history is publicly **readable**; adding and deleting is restricted. The key lock
added on 2026-12-29 also blocks reading and must be opened as a public view without private details.

## Command center

[assets/monitoring-screen-mockup.webp](assets/monitoring-screen-mockup.webp) is an example, not a
final design: county map, tower and River Guard counts by state, tower detail with component
health, recent activity, alerts, reports, administration.

## Device types

Artwork: [RG-1A and RS-1B](assets/device-types-rg1a-rs1b.png),
[CT-1A and CT-1B](assets/device-types-ct1a-ct1b.png),
[CS-1A and EW-1A](assets/device-types-cs1a-ew1a.png). Each device shows its type's image in the
controller, website and mobile apps. A technician picks the type from a list at setup. Every type
uses LoRa and Bluetooth and may carry data and internet for its family. Lights and speaker are
separate capabilities. Health checks and voltage limits differ by type. New types must be easy to
add. RS-1B is the reference tower. RG-1A (River Guard) is a house unit with everything except a
water sensor, and is a family member like a tower. CT-1A and CT-1B have everything except a water sensor.
EW-1A has a water sensor, battery, charger, Wi-Fi and cellular, and no lights or speaker.
Cellular is optional hardware wherever a type has it: report its health only when fitted, never a fault or
warning for a unit without it. CS-1A is not yet defined.

## Towers, alarms and data

- Log every alarm, test or real, with why: own water sensor, another tower, a phone, a test.
- Log every detail of the phone that connected or triggered a test.
- Alarms take LoRa priority; the website and command center update shortly after.
- Towers may only reach neighbours (daisy chain); data must be relayed. Assume at least one tower
  per family has internet. Know that data arrived in the cloud. Keep LoRa traffic low.
- Health is sent to the cloud and stored.
- Alarms travel as fast as possible; no tower-count limit.
- Clearing an alarm clears the whole family; every alarm has an ID.
- A family follows chosen towers of other families and sounds when any one of them is actually wet (no
  daisy chain; towers in between only pass the warning on). Only River Sentry administrators and
  technicians set this, on the platform (preferred) or quickly in the controller app over Bluetooth
  ([follow-lists.md](follow-lists.md)).
- A family owner can, from the controller app, shut off a water alarm and disable their own tower for a
  time (default 24 hours, up to 72), after which it arms itself again. Every list on every phone and the
  website should show it as not protected, with who disabled it and the time left, and River Sentry should
  be told so a technician can attend. Design and status: `riversentry-firmware`
  `docs/owner-credentials-design.md` 4a to 4c. Firmware and controller screens are built on branches, not
  released. The platform shows only "Disarmed": no who, no time left, no notice to River Sentry, and no
  sign of a shut-off. This is separate from River Sentry's own remote disable, shown as "Disabled".

## How the owner wants work done

Work without waiting where possible, with agents, to completion of the plan. Ask only for what
needs the owner. Do not touch production or the store app without the owner.

## Handoff state (2026-12-29)

- Dev environment `rg-riversentry-dev` is live. Entra dev tenant `riversentrydev.onmicrosoft.com`
  (`0a1abd78-007e-4497-8348-fbb65917f32d`). App client ids (not secrets): API
  `2d72be9d-1c0f-4d9e-86bb-d983193bb40a` (scope `access_as_user`), web
  `e1f70dcb-9376-4deb-ac2d-40373c556f66`, mobile `4a16c48d-9ba5-4525-9129-c2a7b4cdfa80`. Email
  sign-up flow exists. The owner switched on email codes for password reset (not yet tried).
  Missing: website credential, Google, Apple, multi-factor policy.
- `main` holds the maintenance lock and startup retry, **not yet released** to production.
- `deploy.yml` now runs the integration and browser tests (not yet triggered).
- Firmware branch `claude/alarm-incidents`: re-trigger finding, event log, update alarm guard fix,
  incident ID and family clear. Not merged, not flashed, needs tests on two lab towers. **Until the
  update guard fix is installed, do not send firmware updates to towers in service:** an alarm may
  not hold or cancel the install.
- Phase 1 (database foundation) is on `dev` and deployed to dev. Seed data now applies at startup without
  migrations and skips records a person edited. Open questions are under "Phase 1 notes" in the plan.
  To confirm with the owner: which capabilities each device type has (the notes above say RG-1A has
  everything except a water sensor; only lights, speaker and no water sensor are set so far).
- Phase 2 (sign-in and permissions in the API, and honest status on the website) is on `dev`; see "Phase 2
  notes" in the plan. Still missing for sign-in: Google, Apple, multi-factor.
- Phase 3 (the website, with sign-in and the management screens) is on `dev`; see "Phase 3 notes" in the
  plan. A real Entra sign-in and the pages inside the store app on a phone have not been tried.
- Phase 4 (tower uploads, incidents, health, live screens) is on `dev`; see "Phase 4 notes" in the plan.
  No tower firmware uploads yet: [tower-ingest-api.md](tower-ingest-api.md) is what it has to implement.
- Phase 5 (licensed API: clients, keys, polling, signed webhooks, admin screens) is on `dev`; see
  [licensed-api.md](licensed-api.md) and "Phase 5 notes" in the plan.
- Tower identity keys and signed records, platform side, are on `dev`: see
  [tower-identity.md](tower-identity.md). Staff only; no tower or controller signs yet.
- Phone certificates, stage 1, platform side: see [phone-certificates.md](phone-certificates.md). The dev
  issuer key app setting still has to be set.
- Phase 6 (platform mobile app: every website page in the app, sign-in, DEV build beside the store app) is
  on `dev`; see [platform-app.md](platform-app.md) and "Phase 6 notes" in the plan. The store build is
  unchanged. A real sign-in in the app, iOS and a physical phone have not been tried.
- Plan phase status is in [implementation-plan.md](implementation-plan.md). Phases are run one at a
  time by agents; check `git log` on `dev` to see what landed before starting one.

To continue in a new session: open the platform or firmware folder and say
"Read docs/requirements.md in riversentry-platform and continue the plan."
