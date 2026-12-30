# Accounts, access and API design

**Status: draft for review. Nothing here is built yet.**

## Principles

1. The API owns all data and every permission check. The website, the mobile app and licensed
   customers are callers of it. Nothing but the API touches the database.
2. Any combination of access is possible: a user holds any number of grants, on any mix of
   areas and families.
3. A family can be in any number of areas.
4. The store app keeps working unchanged ([mobile-app-compatibility.md](mobile-app-compatibility.md)).
5. Never show a tower as healthy from old or missing data.

## Callers

| Caller | Signs in with | Notes |
|---|---|---|
| Public visitor, current store app | nothing | public data only |
| Website | the user's token, held server-side behind a cookie | no database access |
| New mobile app | the user's token | opens web pages with a one-time code, so the user signs in once |
| Licensed customer's system | client key | a program, not a person |
| Tower | per-tower key | sends status and alarms (later step) |

## Accounts and sign-in

**Decided 2026-12-29: Microsoft Entra External ID**, in a customer ("external") tenant, one for
development and a separate one for production.

| Entra does | Our database does |
|---|---|
| sign-up, sign-in, password reset, lockout, multi-factor | roles, areas, families, access grants, plans |

Entra proves who someone is. The API validates its token and decides what they may do. Roles are
never taken from the sign-in provider.

The existing `Users` table stays (subscriptions and push registrations point to it). `ExternalId`
holds the Entra user's object ID. A user row is created at first sign-in, with no grants.
Deleting an account removes both the row's personal data and the Entra user.

### Sign-in choices

| Choice | When |
|---|---|
| Email and password | launch |
| Google | launch |
| Apple | launch |
| Facebook | later, if users ask (needs a Meta app, privacy policy and data deletion instructions) |

- If the mobile app offers Google or Facebook, Apple generally requires a privacy-friendly
  alternative; Sign in with Apple covers it. Check the current App Store rule before release.
- Mobile apps sign in through the phone's browser, not an embedded web page (Google blocks that).
- River Sentry admins, owners, family administrators and anyone who can activate use email and
  password with multi-factor (authenticator app or passkey; not text or email codes).
  Passkeys need a custom domain and are not available to social sign-ins.
- One person may sign in two ways and get two accounts. Grants belong to an account, so provide a
  way to link or merge them. Never link on a matching email address alone without proving both.

### To verify while setting up dev

- How to force multi-factor for users who hold a privileged role in our database. Options: an
  Entra group covered by a Conditional Access policy, kept in step with our grants; or the API
  refusing privileged actions unless the token shows multi-factor was done.
- What account linking the external tenant supports.

### Dev setup steps

1. Create the dev external tenant (needs permission to create tenants). Link billing to the
   subscription.
2. Register three apps: the API (exposing an access scope), the website, and the mobile app
   (public client). The website proves itself with its managed identity or a certificate, not a
   stored password, if the tenant setup allows it.
3. Create a sign-up and sign-in user flow with email and password; enable self-service password
   reset.
4. Add Google and Apple as identity providers. Each needs a developer registration; their secrets
   are entered by an administrator and never committed to the repository.
5. Add the multi-factor policy.
6. Point the dev API and website at the tenant. Allow only the dev addresses as redirects.
7. Sign up a test user, then grant the first River Sentry admin directly in the dev database.

## Grouping and access

```
Area  >──<  Family  ──<  Tower          (new: Area, AreaFamily)
AccessGrant = user + role + (one area OR one family)          (new)
```

A user can see the union of the families they were granted and the families in areas they were
granted. It is worked out on each request, in one place.

| Role on an area or family | View health and history | Manage users | Manage towers | Activate |
|---|---|---|---|---|
| Viewer | yes | no | no | no |
| Administrator | yes | viewers | yes | yes |
| Owner | yes | viewers and administrators | yes | yes |

River Sentry admin is a platform-wide role, not a grant. Only they create areas, link families
and appoint owners. Admins, and anyone who can activate, need multi-factor sign-in.
Every grant, role change and activation is logged.

**Open:** an area grant should not by default allow activating or managing a private family's
towers. Proposal: area grants are view-only unless the family's owner agrees to more.

## Device types

A type is data, not code: code, name, image and a list of capabilities. The existing
`ProductTypes` table is extended to hold them, and admins add new types there.

Capabilities, each independent: water sensor, lights, speaker, battery, charger, Wi-Fi,
cellular. Every device has LoRa and Bluetooth. Cellular is optional hardware on every type that lists it: a unit
may or may not have the modem. Its health is reported only when the unit has it, and a unit without it shows no
fault or warning.

| Code | Name | Known so far |
|---|---|---|
| RS-1B | River Sentry flash flood warning | reference tower |
| RG-1A | River Guard residential flood warning | lights, alarm, internet, Bluetooth; no water sensor |
| CT-1A | Camp Tower | everything except a water sensor |
| CT-1B | City Tower | everything except a water sensor |
| CS-1A | Crossing Sentry low water warning | to be defined |
| EW-1A | Early Warning remote high water sensor | water sensor, battery, charger, Wi-Fi and cellular; no lights or speaker |

- Devices report their type code and capabilities. The website and apps draw health from the
  reported capabilities, so an unrecognised type still shows correctly with a generic image.
- "Not fitted" is shown differently from failed, unchecked and unknown.
- Residential devices (RG-1A) are private by default and are left out of the public
  `/api/devices` list, which carries locations.
- The device's type and capability list are part of the same records that families, areas and
  access grants already apply to.

## Plans

A plan (Community, Personal Alerts, Enterprise) says what is paid for; a grant says what is
allowed. A feature needs both. Plans are checked in the API.

## Licensed API

- A licence client has its own key (stored hashed, shown once), a list of areas and families,
  a set of permissions (`status`, `health`, `alarms`), rate limits, an expiry and a revoke switch.
- Alarms are delivered by webhook (signed, retried, with an event id) and can also be polled,
  so a customer can recover anything missed.
- Every reading carries when the tower was last heard from. Old or unmeasured values are
  `unknown`.
- Licence terms should say the feed is not a sole warning system.

Note: `GET /api/devices` is free, needs no sign-in and includes each tower's state. It cannot be
closed while the store app uses it. What is sold is therefore health, history and pushed alarms.

## Routes

| Routes | Who |
|---|---|
| `/api/devices` and other current public routes | anyone, unchanged |
| `/api/v1/me/*` | signed-in users: own profile, subscriptions, account deletion |
| `/api/v1/towers/*`, `/api/v1/areas/*`, `/api/v1/families/*` | users and licence clients, limited to their grants |
| `/api/v1/admin/*` | River Sentry admins and owners |
| `/api/v1/ingest/*` | towers |

## Things in today's code that affect this

- Startup seeding now leaves records a person edited or deleted alone (done in phase 1).
- Towers do not send anything to the platform yet. Health, alarms and licensing depend on it.
- [push-notifications-plan.md](push-notifications-plan.md) sends alerts from an unprotected admin
  page. Do not build that part until sign-in and roles exist.
- The family list returns contact email and address to anyone. Decide what stays public.

## Build order

1. Accounts, areas, grants, admin screen. Stop the seeding overwrite.
2. Towers report to the platform.
3. Licensed API.
4. Billing, subscriptions, push (needs a new mobile release).
5. Enterprise monitoring.
6. Remote activation and drill reports.
