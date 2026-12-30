# Tower identity and signed records (platform side)

The design is `docs/tower-identity-design.md` in `riversentry-firmware` (read at commit `ebb229d`). This says
what the platform does today. **No tower firmware or controller implements any of it yet**: only
`tools/TowerSimulator` signs.

## Keys

- Each tower has its own ECDSA P-256 key (algorithm 1: SHA-256, signature `r||s`, public key `X||Y`, 64 bytes
  each) and a second P-256 *sealing* key, registered together. The platform stores public keys only.
- Key ID = first 8 bytes of SHA-256(algorithm byte, public key).
- A tower has at most one active key. A key is never reused: not on another tower, not after it was replaced
  or revoked.
- Signed bytes: `RSSIG1\0\0`, message type, algorithm, key ID, node number, log ID, body
  (`src/RiverSentry.Contracts/Identity/TowerSigning.cs`).
- Shared vectors: [test-vectors/tower-identity-v1.json](test-vectors/tower-identity-v1.json), made by a
  separate implementation and including the RFC 6979 P-256/SHA-256 vectors. Firmware and controller must
  reproduce them. The phone record body is SHA-256 of the record as it is on the wire (session, length, body).

## Who may

River Sentry administrators and River Sentry technicians only. No outside companies, no approval step.
An administrator gives or removes the technician role on the person's page (`Users.IsPlatformTechnician`); it
gives nothing else.

| Route | Purpose |
|---|---|
| `POST /api/v1/tower-registrations` | register or replace; idempotent on `clientRequestId` |
| `GET /api/v1/tower-registrations?mine=true` | what the caller registered, for the phone |
| `GET /api/v1/tower-identities` | towers with keys, and recent registrations, replacements and revocations with who did them |
| `GET /api/v1/towers/{id}/identity-keys` | one tower's key history |
| `POST /api/v1/towers/{id}/identity-keys/{keyId}/revoke` | `reason`, `compromisedSince`, `confirm` |
| `PUT /api/v1/users/{id}/platform-technician` | administrators only |

`confirm` is the tower's permanent ID (`RS_` and the last ten digits of its MAC). Revoking always needs it;
registering needs it only when the tower already has an active key.

A registration sends `clientRequestId`, `mac`, `node`, `algorithm`, `protection` (1 software, 2 HSM),
`publicKey`, `sealingKey`, `phoneNonce` (16 bytes), `proof`, `capturedAt`, `firmware`, `confirm`, and for a
tower the platform does not know `typeCode`, `name`, `familyId`, `latitude`, `longitude`. Bytes are base64url.
The answer is `status` `active` (200) or `refused` (409) with `error`, and `needsConfirmation` when only the
confirmation is missing. Malformed requests get 400.

`replacesTowerId` is for swapping an RS-1A (no software) for a registered RS-1B at the same site: send the new
board's `mac`, `typeCode` of a reporting model, and the new permanent ID as `confirm`. The tower record, its
place and its history stay; only the board and type change.

**One device entry per tower.** A tower that already has an entry (same tower number, or `replacesTowerId`) keeps
it: there is no second entry and no "being replaced" state, and every tower is registered as it is put in. A
`typeCode` or `name` sent with the registration changes that entry, once every check and confirmation has passed;
left out or blank, the entry keeps what it has. The type must be a model with software, and an entry of a model
without software needs one. The same applies to registering a tower again with the key it already has. The change
is audited like any other, and the new name is what the public list (`GET /api/devices`) and the store app show.
Administrators can also edit a tower's name, and River Sentry administrators its type, on the website
(**Edit tower** on the tower's page).

The proof shows the sender holds the private key, not that it came from that physical tower. The controls are
who may submit, the second sign-in step, the audit log, and the notices below.

## Second sign-in step (MFA)

Register, replace and revoke are refused (403, and the refusal is recorded) unless the access token's `amr`
claim holds `mfa` or `ngcmfa`. Setting `Authentication:RequireMfaForTowerKeys`; **on by default** everywhere
except Development and Testing. The check fails closed: a token without `amr` is refused. Nothing else needs
MFA, so public sign-up and sign-in are unaffected. The legacy upload keys (`TowerKeysController`) are not
behind it.

**DEV state: enforcement is OFF** (`Authentication__RequireMfaForTowerKeys=false` on `riversentry-api-dev`),
because no one can complete MFA there yet. The DEV API app registration now asks for `amr` in access tokens.
Whether an external-tenant token really carries `amr=mfa` has **not** been seen; check it before turning the
setting on. The Azure CLI cannot do the rest (no policy permissions). In the Entra admin center, in the
**riversentrydev** tenant only:

1. Entra ID > Authentication methods > Policies: enable **Email OTP** (and/or a software OATH token /
   Microsoft Authenticator). SMS is a paid add-on: leave it off.
2. Groups: create `tower-key-staff` and add the River Sentry administrators and technicians. Keep one
   emergency administrator out of it.
3. Conditional Access > New policy: Users = `tower-key-staff`; Target resources = the River Sentry dev app
   registrations (API and website); Grant = require multifactor authentication; state On. External tenants may
   require security defaults to be off first. Do not target "All users": the public must sign in without MFA.
4. Sign in as a member on the DEV website, complete the second step, and confirm the access token has
   `amr` containing `mfa`.
5. `az webapp config appsettings set -g rg-riversentry-dev -n riversentry-api-dev --settings
   Authentication__RequireMfaForTowerKeys=true`, then register or revoke a simulated tower's key.

A member who is added later, or staff left out of the group, is simply refused at registration.

## Administrators are told

Replacing or revoking a key writes an `AdminNotice` in the same transaction. Every platform administrator sees
a red bar on every page until **they** press "I have seen this" (`GET /api/v1/admin-notices`,
`POST /api/v1/admin-notices/{id}/acknowledge`); the notice and each acknowledgement are audited. No email or
push is sent: the platform has no sender (`StubNotificationDispatcher` only). Email would need a provider such
as Azure Communication Services Email (a new, paid resource), a verified sending domain and a sender worker.

## What the public sees

- A **new** tower of a reporting model is in the public map, anonymous routes and the store app's
  `/api/devices` only once it has been registered at least once (revoking later does not hide it). An alarm
  from a tower that is not yet public is therefore not shown publicly. Signed-in people see the towers they have access to,
  public or private, marked "Not registered yet": in the tower lists and pages, Locations and the alarm history
  (`GET /api/v1/towers/unregistered-alerts`, added to the public history by the website). Anonymous lists and
  routes are unchanged.
- Towers that existed before carry `GrandfatheredAt` (set by the migration) and stay public.
  `PublicListing:GrandfatherCutoffUtc` can end that; it is left unset.
- A model without software (`ProductTypes.ReportsState = false`, today only **RS-1A**) is always **Armed**,
  never stale, never labelled, and public as before. Replacing it keeps the record listed: until the new
  board is registered the record is still the RS-1A (Armed, although the hardware may already be out); once
  converted it is Unknown until the new tower reports. A record that has ever uploaded counts as reporting.
- A reporting tower that has never reported is **Unknown** (0) and offline, never Armed.

## What signatures are worth

Each stored event, status and phone record is `unsigned`, `unknownKey`, `verified`, `badSignature` or
`revokedKey`. Nothing is dropped. The transport key (`rst_...`) verifies nothing: only the tower's signature.
A signed status sent again is ignored only when a **verified** copy is already held: the signed bytes carry no
key or signature, so a copy under another signature must not shut out the tower's own.

For a tower that **has had** a key (stricter than the design, which speaks of an active key, so that revoking
a key cannot reopen the door):

- an unverified alarm is stored, raised and labelled "Unverified";
- only verified records end what verified records raised;
- an unverified report never replaces a verified one unless it is newer and says there is an alarm; a newer
  unverified report is shown beside the signed readings;
- "saved up to" advances over verified records only, and a section with others is answered with code 4;
- "oldest event number" (records declared gone) is taken only alongside something verified.

A tower with no key behaves as before, labelled unverified. Registering rechecks stored records. A repeat that
verifies upgrades the stored row. Revoking with `compromisedSince` flags records dated after it for review;
they stay stored, but a flagged report no longer counts as verified and a flagged "off" no longer ends a
verified alarm.

`verified` is on `/api/v1/live`, tower pages, incidents and the licensed feed. On the website's routes it is
sent only to administrators, technicians and that tower's Owners and Administrators; for everyone else, and
for RS-1A, the property is left out (never turned into "verified"). Alarms show to everyone as before. A revocation does not remove a
board from its radio family.

## Differences from the design, and not built

- No `TowerRegistrations` table: the request's fields are on the `TowerIdentityKeys` row, and refused attempts
  are in the audit log.
- **Not built:** tower certificates and revocation notices for cross-family warnings; technician certificates
  and signed tower time; successions (`/api/v1/tower-successions`); self-signed gateway uploads (`TowerSig`)
  and the `UnknownTowerUploads` quarantine; family key orders (the sealing key is only stored).
- Nothing here has run against real hardware.
