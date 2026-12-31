# River Sentry licensed API

For customers with a licence. It lets your system read the health and alarms of River Sentry towers.

**This feed is not a sole warning system.** Towers warn on their own, on site. Data reaches this API only when
a tower can get it to the internet, which can be late or not at all. No news is not "all clear".

## Your key

River Sentry gives you one key, shown once: `rsk_...`. Keep it secret, server side only. Send it with
every request:

    Authorization: ApiKey rsk_...

A key has permissions (`status`, `health`, `alarms`), the areas and families it covers, an expiry date and a
request limit per minute. It only ever shows **public** towers. Ask River Sentry to replace a key (two can be
live while you change over) or to revoke it.

| Answer | Meaning |
|---|---|
| 401 | The key is wrong, revoked or expired |
| 403 | The key does not have the permission |
| 404 | No such tower, or it is not covered by your licence |
| 429 | Too many requests: wait for `Retry-After` seconds |

Base address: `https://<api>/api/licensed/v1`. All times are UTC. New fields may be added to any answer:
ignore those you do not know, and treat an unknown word (a new alarm kind, say) as possibly serious.

## Towers

`GET /me` — your permissions, expiry and limit.
`GET /towers` and `GET /towers/{id}`:

```json
{
  "id": "…", "name": "…", "family": { "id": "…", "name": "…" }, "typeCode": "RS-1B",
  "location": { "latitude": 30.05, "longitude": -99.35, "description": "…" },
  "status": { "state": "armed", "drill": false, "lastMeasuredAt": "2027-01-01T12:00:00Z" },
  "health": {
    "overall": "ok", "fresh": true, "measuredAt": "2027-01-01T12:00:00Z",
    "checks": [ { "name": "battery", "label": "Battery", "status": "ok", "cause": null } ],
    "batteryVolts": 12.8, "dcVolts": null, "waterSensor1Wet": false, "waterSensor2Wet": false,
    "firmwareVersion": "1.0.48"
  },
  "activeAlarms": []
}
```

- `status`, `health`, each active alarm and each event's `alarm` carry `verified`: whether the tower's own
  signature backs it. No tower in service signs yet, so expect `false`; treat an unverified alarm as an alarm.
- `location` and `status` need `status`; `health` needs `health`; `activeAlarms` needs `alarms`. Otherwise null.
- `status.state`: `armed`, `disarmed`, `alarm` or `unknown`.
- `disabled`: River Sentry has disabled the tower; it is not protecting and is never reported as `armed`.
- `health.overall`: `ok`, `warning`, `fault`, `incomplete` or `unknown`.
- A model without software (RS-1A) is always `armed` with `lastMeasuredAt` null. **Otherwise a tower not measured in the last 30 minutes is `unknown`**, with no voltages or water readings. Known
  faults stay listed. An alarm is never cleared just because it is old.
- `null` means not measured. It never means good.

## Alarm events (polling)

`GET /events?after={cursor}&limit=100` (at most 500), oldest first.

```json
{
  "events": [
    {
      "id": "…", "type": "alarm.started", "recordedAt": "2027-01-01T12:00:05Z",
      "towerId": "…", "towerName": "…", "family": { "id": "…", "name": "…" },
      "alarm": {
        "incidentId": "…", "kind": "water", "reality": "real", "cause": "waterSensor",
        "startedAt": "2027-01-01T12:00:00Z", "startedByTowerClock": true, "endedAt": null, "endedBy": null
      }
    }
  ],
  "nextCursor": "12345", "hasMore": false
}
```

Start without `after`, store `nextCursor`, and pass it next time. Ask again at once while `hasMore` is true.
Following the cursor, you get every event once, in the order the platform recorded them.

- One event is one tower's part in one alarm (`incidentId`) changing. `alarm.ended` can arrive **without** an
  earlier `alarm.started` when the whole alarm was over before the platform heard of it.
- `recordedAt` is when the platform recorded it; `startedAt` is when it happened (when the tower had no
  clock, `startedByTowerClock` is false and it is when the platform heard). Do not treat old as current.
- `kind`: `water`, `upstream`, `fire`, `tornado`, `storm`, `shooter`, `drill`, `unknown`.
- `reality`: `real`, `drill` or `unknown`. **Treat `unknown` as real.**
- `cause`: `waterSensor`, `relayed`, `phone`, `cloud`, `timer`, `restart`, `unknown`.
- `endedBy`: `event` (the tower reported the end) or `report` (a later measurement showed no alarm).
- An event is shown only if the tower was public, and in a family you are licensed for, both when it happened
  and now. If your coverage is widened later, older events are not re-sent to a
  cursor already past them.

Poll about once a minute or less often if you also use webhooks.

## Webhooks

River Sentry can POST each new event to your `https` address (port 443 or 8443, on the public internet; no
user name, query string or redirect). Give River Sentry the address; you receive a signing secret
(`whsec_...`) once. The body is one event, in the shape above.

| Header | |
|---|---|
| `RiverSentry-Signature` | `t=<unix seconds>,v1=<hex>` |
| `RiverSentry-Event-Id` | the event's `id`; the same on every retry |
| `RiverSentry-Delivery-Id` | one id per event and webhook |

Verify before trusting: `v1` is HMAC-SHA256, keyed with the whole secret as text, of `t`, a full stop and the
exact body bytes. Compare in constant time, and refuse a `t` more than 5 minutes from your clock.

```python
import hmac, hashlib, time
def verify(secret: str, header: str, body: bytes) -> bool:
    parts = dict(p.split("=", 1) for p in header.split(","))
    expected = hmac.new(secret.encode(), parts["t"].encode() + b"." + body, hashlib.sha256).hexdigest()
    return hmac.compare_digest(expected, parts["v1"]) and abs(time.time() - int(parts["t"])) < 300
```

- Answer `2xx` within 10 seconds, then do your work. Anything else, a redirect included, is a failure.
- A failed delivery is tried again after 30 seconds, 2 minutes, 10 minutes, 1 hour and 6 hours, then given up.
- Events can arrive **more than once** and **out of order**: ignore an `id` you have handled, and use
  `startedAt`/`endedAt` for order. An end can arrive before its start.
- After 15 failed attempts in a row the webhook is turned off. River Sentry turns it on again; waiting events
  less than 24 hours old are then sent. Older ones are never sent late: poll for them.
- Webhooks can fail silently from your side. **Poll as well** to recover anything missed.

## For River Sentry administrators

Clients are made, and their keys and webhooks managed and revoked, on the website under **Licensed API**
(`/api-clients`). Terms of the licence should repeat that the feed is not a sole warning system.

### Changing a client

**Data tables > Licensed clients** (`/admin/api-clients`, or *Edit or see history* on the client's page)
changes a client's name, permissions, areas, families, expiry date and requests per minute. The customer
keeps the same key: nothing has to be sent to them. The website lists what is being added and removed and
asks for confirmation before saving.

- A change applies from the client's next request. A removed permission, area or family is gone at once for
  its keys and for polling, and webhook deliveries still waiting that it no longer covers are cancelled.
  Giving the cover back does not send those.
- A new area or family shows its towers at once. Webhooks carry what is recorded from then on.
- The same rules as for a new client apply: at least one permission, at least one area or family, 1 to 600
  requests a minute, and a changed expiry date must be ahead, by no more than 730 days.
- An expired client can be changed, and a later expiry date brings its keys back to work. A revoked client
  cannot be changed: make a new one.
- If someone else changed the client after you opened it, your save is refused. Reload and do it again.

### History

*History* on a client shows every change to it, its coverage (areas and families added and removed), its
keys and its webhooks: who, when, before and after. Key hashes and webhook secrets are shown only as
redacted. The same entries are in the audit log, and the client and coverage tables keep their past rows in
SQL (temporal tables).

The API behind these screens, for River Sentry administrators only, is `/api/v1/admin/api-clients`
(`GET` list and one record, `PUT` with the record's `version`) and `/api/v1/admin/history/ApiClient/{id}`.
