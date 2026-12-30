# Central monitor, event history and notifications

Web: `/monitor` (`?view=wall` for a command-centre screen), `/events`, `/following`, `/notifications`.
The platform app shows the same pages with `?shell=mobile&appv=2`. Nothing in the released store app's
contract changed.

## API

| Route | Who | What |
|---|---|---|
| `GET api/v1/public/monitor` | anyone | public towers only; no health, voltages, water or firmware |
| `GET api/v1/monitor` | signed in | every tower the caller may see; River Sentry administrators see all |
| `GET api/v1/events` | signed in | `towerId`, `familyId` or `areaId`; `types`, `from`, `to`, `page`, `pageSize` |
| `GET api/v1/events/export.csv` | signed in | the same filters, up to 5000 rows; says when it is not complete |
| `GET api/v1/towers/{id}/reports` | viewer | report history |
| `GET api/v1/towers/{id}/record` | administrator | permanent ID, hardware, network, dates, owner address |
| `GET/PUT/DELETE api/v1/follows` | signed in | follow a tower, family or area; choose what to be told |
| `GET api/v1/notifications`, `/unread`, `POST .../read`, `/read-all` | signed in | the inbox |

## Rules

- A model without software (RS-1A) is Armed, its only state, with a note that it does not report. No health
  is claimed for it.
- A tower not heard from for 30 minutes is "not known", never armed or healthy. A dry water input is only
  said of a current report; a wet one stays on screen. Voltages are only shown from a current report.
- Following gives no access. Visibility is worked out again each time something is told or listed.
- Public-only towers: alarm, drill and maintenance events only, without notes or names.
- "Unverified" is only told to staff and family administrators. Key changes are staff events.

## Notifications

`NotificationEvaluator` runs after each upload and every minute (hourly when nothing is followed or heard).
A thing is told once (`DedupKey`). It also writes `TowerHistory` (contact lost and regained, faults raised and
cleared), which starts when this is first deployed: there is no earlier history of those.
Settings: `Notifications:Worker` (false turns it off), `Notifications:IntervalSeconds`. Lines are kept 90 days.

**The inbox is the only channel.** `INotificationChannel` has no implementation. To add them the owner needs:

- Push: an Apple Push Notification key and a Firebase project for Android; code that registers each phone's
  token; a new store release of the app. Azure Notification Hubs, if used, is a paid resource.
- E-mail: a sender such as Azure Communication Services (paid) with a verified domain.
- Either way: an outbox with retries, and unsubscribe. Text must not promise to be a warning system.

Payment: `FollowEntitlements` allows everyone today and is where a plan check goes.

## Not built

- Silencing or disabling towers remotely (designed separately). The tower page has a placeholder for staff.
- Disable, re-enable and shut-off events do not exist yet; arm, disarm and command events do.
- CSV export is not offered inside the app, whose web view cannot save files.
