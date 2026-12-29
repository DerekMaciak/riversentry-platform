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

The proof shows the sender holds the private key, not that it came from that physical tower. The controls are
who may submit, the audit log, and the list of replacements on the Tower keys page. Administrators are not
sent a message. Multi-factor sign-in is **not** enforced (not set up in Entra).

## What signatures are worth

Each stored event, status and phone record is `unsigned`, `unknownKey`, `verified`, `badSignature` or
`revokedKey`. Nothing is dropped. The transport key (`rst_...`) verifies nothing: only the tower's signature.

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

`verified` is on `/api/v1/live`, tower pages, incidents and the licensed feed. A revocation does not remove a
board from its radio family.

## Differences from the design, and not built

- No `TowerRegistrations` table: the request's fields are on the `TowerIdentityKeys` row, and refused attempts
  are in the audit log.
- **Not built:** tower certificates and revocation notices for cross-family warnings; technician certificates
  and signed tower time; successions (`/api/v1/tower-successions`); self-signed gateway uploads (`TowerSig`)
  and the `UnknownTowerUploads` quarantine; family key orders (the sealing key is only stored).
- Nothing here has run against real hardware.
