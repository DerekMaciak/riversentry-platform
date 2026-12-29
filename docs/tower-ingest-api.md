# Tower ingest API

How towers get events and health into the cloud. This is the contract firmware implements. The code is
`src/RiverSentry.Contracts/Ingest/TowerWire.cs`; `tools/TowerSimulator` speaks it. **No tower firmware
implements it yet.**

Nothing here may delay or block local sensing or alarming. Upload only from the main loop, after outputs and
radio have been handled.

## 1. Words

| Word | Meaning |
|---|---|
| Node number | The tower's 32-bit LoRa number: FNV-1a of its six MAC bytes (`secure_lora_node_id_for_mac`) |
| Gateway | A tower with internet that uploads for itself and for towers of its family |
| Origin | The tower a record is about. A gateway never edits an origin's records |

## 2. Keys

- A River Sentry administrator registers the tower on the website (MAC address, type, family) and issues a key
  on the tower's page. The key is shown once: `rst_<32 hex>_<secret>`, at most about 80 characters.
- The platform stores only a SHA-256 hash of the secret. A tower can have two live keys (to change one), and
  revoking stops a key at once.
- Only gateways need a key. Keep it in protected storage; never print it or send it over LoRa.
- A key uploads for its own tower and for other towers **in the same family**, and only under its own node
  number. So a stolen key can write false records for that family, and nothing else.
- The upload key does not say who made a record. A tower signs its own records with its identity key
  ([tower-identity.md](tower-identity.md)); unsigned ones are accepted and labelled unverified.

## 3. Request

    POST https://<api>/api/v1/ingest
    Authorization: Tower rst_...
    Content-Type: application/octet-stream

At most 65,536 bytes. All numbers little-endian. No padding.

### Header (16 bytes)

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | `RSU1` |
| 4 | 1 | version: 1, or 2 when anything is signed |
| 5 | 1 | 0 |
| 6 | 2 | number of tower sections |
| 8 | 4 | gateway's node number (must be the key's tower) |
| 12 | 4 | 0 |

### Tower section (20-byte header, then its data)

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | origin node number |
| 4 | 4 | **log id**: random, made when the event log is found empty, kept with the log. 0 if none |
| 8 | 4 | oldest event number the tower can still send (0 = unknown) |
| 12 | 4 | newest event number written (0 = none). With a status block: as it was when the status was measured |
| 16 | 1 | number of event records |
| 17 | 1 | number of phone records |
| 18 | 1 | 1 if a status block follows, else 0 |
| 19 | 1 | 0 |

Followed by the event records, then the phone records, then the status block.

**Version 2** differs only in that each event record, each phone record and the status block is followed by a
flag byte: 0, or 1 and then the key ID (8) and signature (64). A signed status continues with boot counter (4),
clock quality (1) and Unix time at measurement (4). Version 1 stays accepted.

The log id is **new work for the firmware**. Without it, an erased log that starts again at 1 looks like
repeats (they are still stored, and counted as "numbers reused", but the receipt cannot be trusted).

### Event record (64 bytes)

Exactly the bytes `rs_event_encode` produces (`rs_event_log.c`), so a gateway forwards what it holds:

| Offset | Field | Offset | Field |
|---|---|---|---|
| 0 | `0x45` | 36 | hops (2) |
| 1 | version 1 | 38 | phone session (2), 0 = none |
| 2 | kind 1 (event) | 40 | type |
| 4 | sector generation (4) | 41 | alarm kind |
| 8 | sequence (4), from 1 | 42 | cause |
| 12 | tower node number (4) | 43 | cause detail |
| 16 | incident: origin node (4) | 44 | 1 real, 2 drill, 0 unknown |
| 20 | incident: origin's number (4) | 45 | clock quality, 0 = no clock |
| 24 | received from node (4), 0 = none | 46 | water inputs (bit 0, bit 1), 0xFF = unmeasured |
| 28 | Unix time (4) | 47 | battery volts x10, 0xFF = unmeasured |
| 32 | uptime seconds (4) | 48 | DC volts x10, 0xFF = unmeasured |
| | | 60 | CRC-32 (IEEE) of bytes 0 to 59 |

Types: 1 alarm on, 2 alarm off, 3 arm, 4 disarm, 5 command received, 6 command refused, 7 restart, 8 fault.
Alarm kinds: 1 water, 2 upstream, 3 fire, 4 tornado, 5 storm, 6 shooter, 7 drill.
Causes: 0 unknown, 1 own water sensor, 2 relayed, 3 phone, 4 cloud, 5 timer, 6 restart.

Rules the platform applies, so firmware must follow them:

- **Alarm on** carries the incident it belongs to. Incident 0 means this event starts its own.
- **Alarm off** names the incident it ends, one record per incident held. An "off" that names none ends nothing.
- An incident is never ended by silence or age. If an "off" is lost, a later status saying the tower is not
  alarming, measured after the "on" (same log: newest ≥ the "on" number), ends that tower's part.

### Phone record

`session (2)`, `length (2)`, then `length` bytes:

| Field | Size |
|---|---|
| role: 1 technician, 2 owner admin, 3 owner member | 1 |
| 0 | 1 |
| bond id | 4 |
| phone's Unix time, 0 = not given | 4 |
| latitude x 10^7, `0x7FFFFFFF` = not given | 4 |
| longitude x 10^7, `0x7FFFFFFF` = not given | 4 |
| app install id, manufacturer, model, OS, app version, person | each: length (1) + UTF-8 |

Newer firmware may append fields; they are ignored. A session number is used once per log. Send a phone record
with (or before) the events that refer to it.

### Status block (40 bytes)

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | **age**: seconds since the tower measured this. `0xFFFFFFFF` = unknown (then it is ignored) |
| 4 | 4 | tower uptime seconds |
| 8 | 1 | `rs_state_t` |
| 9 | 1 | water inputs, 0xFF = unmeasured |
| 10 | 1 | battery volts x10, 0xFF = unmeasured |
| 11 | 1 | DC volts x10, 0xFF = unmeasured |
| 12 | 4 | firmware version, major<<24 \| minor<<16 \| patch; 0 = unknown |
| 16 | 24 | `rs_health_wire_t`, unchanged (format 0 = no health report) |

- **Age must be worked out again at each send**: the gateway adds how long it has held the block, and each hop
  adds its own holding time. An age that is too small makes old data look current.
- Never put a placeholder in a voltage: unmeasured is `0xFF`.
- Send health for every tower at least every **10 minutes**. The platform shows a tower as unknown after
  30 minutes without a measurement.

## 4. Response

`200` with `application/octet-stream`:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | `RSR1` |
| 4 | 1 | version = 1 |
| 5 | 1 | 0 |
| 6 | 2 | number of receipts (one per section, in order) |
| 8 | 4 | server's Unix time (may be used to set a clock) |

Each receipt:

| Size | Field |
|---|---|
| 4 | origin node number |
| 4 | log id |
| 4 | **saved up to**: every event up to this number is stored (or was declared gone) |
| 1 | code: 0 ok, 1 unknown tower, 2 some records bad, 3 try again, 4 stored but not verified, keep your copy |
| 1 | number of missing ranges (at most 8) |
| 2 | 0 |
| 8 each | missing from, to (inclusive) |

The gateway carries each receipt back to its origin over LoRa. The origin:

- uses it only if the log id is its own and the code is 0 or 2, then calls `rs_event_log_confirm`;
- may discard only events up to "saved up to";
- sends the missing ranges again. If it no longer has them, it raises "oldest event number" and the platform
  counts them as lost.

| HTTP | Meaning | Do |
|---|---|---|
| 200 | see receipts | |
| 400 | not well formed; **nothing** was saved | a firmware fault: do not repeat unchanged for ever |
| 401 | key wrong or revoked | keep the data; report a set-up fault |
| 403 | key belongs to another tower | same |
| 413 | too big | split |
| 429 | too many requests | wait for `Retry-After` |
| 5xx, no answer | | retry, backing off; keep the data |

Sending the same data again, through the same or another gateway, changes nothing.

## 5. LoRa budget

Over LoRa an event is 64 bytes (within the 180-byte link limit, two per frame) and a status 40 bytes. Order of
priority: alarm, control and results, event upload, receipts, health. Alarm frames carry none of this.
Bundle health hop by hop and keep only the newest per tower. Stretch the health interval as a family grows,
up to the 10 minutes above; for families too large for that, change the platform's 30-minute limit, do not
send old data as new.

## 6. Not defined yet

- The LoRa messages that carry records and receipts between towers, and how a tower finds its gateway.
- How the controller writes a key to a tower.
- Commands from the cloud to towers.

## 7. Simulator

    dotnet run --project tools/TowerSimulator -- new-keys --keys <file outside the repository>
    dotnet run --project tools/TowerSimulator -- demo --url <api> --keys <file> [--minutes 30]

`new-keys` prints a `Simulation__KeyHashes` value. While the API has that setting, it keeps a private family,
"SIMULATED towers (test data)", with towers "SIMULATED tower 1..5". Removing the setting (and restarting)
deletes them with everything they uploaded. Never set it in production. Other commands: `water`, `drill`,
`clear`, `heartbeat`. The simulator refuses any API that is not local or a `-dev` host.
