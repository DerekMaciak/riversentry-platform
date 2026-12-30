# Remote tower commands (platform side)

River Sentry can turn a tower's alarm off, disable it for up to 72 hours, disable it permanently and enable it
again. The tower side and the wire format are in the firmware repository:
`docs/remote-commands-tower-contract.md` (the design is `docs/remote-commands-design.md`).

**A command is done only when the tower's own signature says so.** Screens show queued, on a phone,
delivered, applied, refused, expired or cancelled. "Delivered" is never "applied". (The API's `status` values are
`requested`, `onPhone`, `delivered`, `confirmed`, `refused`, `expired`, `cancelled`.)

## Who may

| Action | Who |
|---|---|
| Turn alarm off, disable, permanent, enable, cancel | the one named owner (`RemoteCommands:Owner`), who must also be a River Sentry administrator |
| Stop all signing | any River Sentry administrator |
| Allow signing again | the named owner |
| Read what was done | River Sentry administrators; family administrators and owners for their towers |

Commands need a second sign-in step (`Authentication:RequireMfaForRemoteCommands`, on by default outside
Development and Testing), a reason and the typed tower or family name. Every request, refusal and answer is
audited. All River Sentry administrators and the family's owners get an inbox message. There is no email yet.

## Limits

- Water alarm off: the tower sounds again after 5 minutes if still wet; 3 times per tower in 24 hours.
- Disable: 10 towers per day and 3 families per hour (`RemoteCommands:MaxTowersPerDay`, `MaxFamiliesPerHour`).
  A family of more than 10 towers cannot all be disabled in one day unless the setting is raised.
- "Stop all signing" lets only enable through.

## Settings (API)

| Setting | Meaning |
|---|---|
| `RemoteCommands:CommandKey` | PKCS8 private key of the command key, PEM or its base64 on one line. Secret |
| `RemoteCommands:CommandCertificate` | hex of the 134-byte command certificate signed by a root |
| `RemoteCommands:Owner` | the owner's user id or email |
| `RemoteCommands:RootPublicKeys` | optional list (hex); if set, an uploaded permanent certificate is checked against it |
| `RemoteCommands:MaxTowersPerDay`, `MaxFamiliesPerHour` | limits, above |

Without a key and certificate the screens say the feature is not available. The root keys and the permanent key
are never put on the server.

```
py -3 scripts/remote_commands.py cert command --serial 1 --root root-main     # in the firmware repository
```

A new command certificate (higher serial) makes towers start their command numbers again, and ends the old one.

## Permanent disable

1. The owner requests it. The towers get a 72 hour disable at once.
2. The screen shows the command to run on the computer that holds the permanent key:
   `py -3 scripts/remote_commands.py command permanent ... --sign-permanent`.
3. The signed frame it prints is pasted back (the first time also the permanent certificate).
4. It is permanent only when the tower confirms. Unsigned, it ends after 72 hours.

## How commands reach towers

`POST /api/v1/tower-commands` with the tower's upload key: the tower sends signed answers and status, and is
given certificates, commands and receipts, for itself and for family towers that have not polled recently
(it carries those by radio). A command is signed when it is handed over, dated against the tower's own clock,
so a tower never heard from cannot be commanded until it reports.

## Carried by a phone (towers without internet)

The controller app carries the same signed frames over Bluetooth. The phone decides nothing: the tower checks
every signature, key, boot, deadline and number exactly as it does for any other route.

Who: River Sentry administrators and technicians for any tower; family administrators and owners for theirs.
Commanding is still the named owner's alone.

| Route (signed in) | What it does |
|---|---|
| `POST /api/v1/remote/carry/collect` | signs what the caller may carry and returns certificates, command frame, `usableSeconds` and the towers it can be given to. Recorded: the screens then say "on a phone" |
| `POST /api/v1/remote/carry/report` | `handed`: which commands the phone gave to which tower (shown as delivered, the phone's word); `answers`: the towers' signed answers and statuses, verified like a tower's own poll. Returns receipts |

* A command is dated against the tower's clock. A tower never heard from cannot be commanded until a signed
  status reaches the platform, which a phone at the tower can bring (`getRemoteStatus`, then `report`).
* A held frame runs out: at most 10 minutes for alarm off and 60 minutes for the others, and never past the
  command's own end. A tower that restarted refuses it (`restarted`) and it is queued again.
* `ageSeconds` on an answer says how long the phone held it. At most one hour is believed. Too small an age only
  makes the next command run out early; the tower refuses one dated too far ahead.
* A disable a phone has collected has left the server: cancelling it sends an enable. A cancelled alarm off may
  still be delivered by that phone until it runs out.
* While signing is stopped, phones are given only enables. A frame a phone already holds cannot be recalled.

## What a disabled tower looks like

Never "Armed". `GET /api/devices` (store app): same fields; `state` is 6 (Offline) unless alarming, `isOnline`
false, and `name` ends in ` (DISABLED)`. When a timed disable has ended but the tower has not reported since,
`state` is 0 (Unknown). Other APIs also carry `disabled` and `disabledUntil`. Disable and enable appear in event
history (`types=remote`) and the monitor.

## Not built

- Email or push notifications, and daily reminders while a tower stays disabled.
- A fresh or phishing-resistant sign-in step immediately before each command.
- A separate signing service or hardware key store: the command key is an app setting.

## Testing

`RemoteWireTests` (the firmware's vectors, byte for byte), `RemoteCommandTests`, `RemoteScreenTests`. The
platform was also run once against the firmware's `rs_remote.c` built on a PC: disable, enable, permanent
(both signatures), enable and alarm off were all accepted by the tower code and its answers by the platform.
That is not a test on a tower.

Phone carry, lab Tower 1 (2026-12-30): a locally run platform with the lab command key, the controller's own
carry classes and HTTP client, and Bluetooth from a Windows PC (not a phone). A disable and an enable were
collected, delivered with the platform unreachable, applied by the tower and shown confirmed only after its signed
answers were uploaded. Not run on hardware: alarm off, permanent disable, a command sent on by radio, a tower
restart between collect and delivery, iOS or Android.
