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
| `GET api/v1/notifications`, `/unread`, `POST .../read`, `/read-all` | signed in | the inbox, line by line; `/unread` also counts entries and alarms on now |
| `GET api/v1/notifications/feed`, `POST .../entries/{id}/read` | signed in | the Notification Center: `tab` (all, unread, alarms, faults, admin), `familyId`, `areaId`, `page`, `pageSize` |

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

## Notification Center

The bell opens a panel over the page (the whole screen on a phone); `/notifications` shows the same list with pages.

- One entry per incident, with its updates inside. A fault, lost contact or disarming is one entry per tower until
  it is reported over; remote commands group from the request, or for a day. Grouping is worked out on each read:
  nothing new is stored and there is no migration.
- Alarms that are on are pinned on every tab, filter and page, read or not. State comes from the towers, not the
  last line: with nothing current it says so, and only a report that it ended is shown as ended. Lines about an
  alarm that is still on are not removed by the 90 day clean-up.
- Only alarms the person asked to hear about are listed here. The monitor shows the others.
- Built for WCAG 2.2 AA: the panel is a dialog (focus moves in and returns, Tab stays inside, Escape closes), a
  new real alarm is announced, state is always said in words.

## Not built

- Daily reminders while a tower stays disabled. Remote disable and alarm off: [remote-commands.md](remote-commands.md).
- CSV export is not offered inside the app, whose web view cannot save files.
