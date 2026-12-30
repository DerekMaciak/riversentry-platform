# Phone certificates, stage 1 (platform side)

The contract is `docs/certificate-format.md` in `riversentry-firmware` (bytes, proofs and routes). This says
what the platform does and how to set it up. Certificates work **beside** the existing tower codes.

## Setting up the dev App Service

One app setting on `riversentry-api-dev`: `PhoneCredentials__IssuerKey`, the issuer's P-256 private key as
PKCS8, either a PEM block or its base64 on one line. Without it the API answers "not configured" (503) to
enrol, approve, renew, `issuer` and `revocations`; listing, rejecting and revoking still work.

Lab towers pin one issuer public key (`rs_cert_lab_issuer.h` in the firmware), so dev must use the matching
lab private key, which lives only on the development computer. From PowerShell there, without showing it:

```powershell
$pem = Get-Content -Raw "$HOME\.riversentry\lab-cert-issuer\issuer-key.pem"
$key = $pem -replace '-----[^-]+-----', '' -replace '\s', ''   # needs a "BEGIN PRIVATE KEY" (PKCS8) file
az webapp config appsettings set -g rg-riversentry-dev -n riversentry-api-dev `
  --settings "PhoneCredentials__IssuerKey=$key" --output none
Remove-Variable pem, key
```

Then check that `GET /api/v1/phone-credentials/issuer` answers the public key in the firmware header.
**Do not put the lab key on production.** Production needs its own key and firmware that pins it.

## What the API does

- Anyone signed in may enrol an owner phone (guarded key required). Technician phones: River Sentry
  administrators and technicians only. Proof of possession is checked for each key.
- Only an administrator approves (with the second sign-in step wherever tower keys need it,
  `Authentication:RequireMfaForTowerKeys`) or rejects. For owners they enter the tower family number and role.
  **Nothing checks that number against the platform's families**: the platform does not know which tower family
  number a family's towers hold.
- Technician certificates run 7 days, owner certificates 365, never past the approval's end date. Only the
  person can fetch or renew theirs.
- One phone has **one serial** for all its certificates, so revoking it takes one of the 128 list places.
- The person or an administrator may revoke. Removing the staff role revokes technician phones; deleting an
  account revokes all its phones. There is no separate "disabled user" state on the platform.
- The list takes a new number only when its serials (or the issuer key) change. It holds revoked serials until
  their certificates expire. When 128 are on it, a further revocation still stops renewal, is answered with
  409 and a warning, shows `onRevocationList: false` and is flagged on the admin page; it goes on when a place
  comes free. Reading the list signs it again when something has expired.
- A key that was enrolled or revoked cannot be enrolled again (a rejected request can be repeated).
- **Restoring the database from a backup** can forget revocations and set the list number back. Towers ignore
  a lower number, so they keep the newer list, but new revocations reach them only once the number passes it:
  revoke again and check the number against a tower's `certHello`.

## Routes: as in section 9 of the contract

Additions only: entries carry `onRevocationList` (null unless revoked with a certificate still running);
revoke answers 409 `{error}` when the list could not take it (the revocation is recorded); "not configured" is
503 `{error}`. Errors are `{error}`. `approve`, `reject` and `revoke` answer the entry; `POST` answers 201.

## Not built

- Android attestation is stored as sent and **not checked** (`attestationVerified` is always false). Nothing
  for iOS App Attest.
- No offline root or intermediate, no key rotation (changing the issuer key strands towers that pin the old
  one), no key in a vault or HSM.
- No email or push to administrators about waiting requests or a full list.
- No page for a person to see or revoke their own phones; the controller app uses the API.
