# River Sentry UX design

Proposed 2026-12-29. Design only: nothing here is built. It follows
[requirements.md](../requirements.md), [accounts-and-access-design.md](../accounts-and-access-design.md),
[implementation-plan.md](../implementation-plan.md) and
[mobile-app-compatibility.md](../mobile-app-compatibility.md).

Mockups (static, sample data, open from disk):
[command center](mockups/command-center.html), [tower list](mockups/tower-list.html),
[tower detail](mockups/tower-detail.html), [users and access](mockups/users-grants.html).
Query switches: `?shell=mobile`, `?theme=light`, `?state=offline|loading|error|empty`
(`offline` on the command center; the other three on the command center and tower list).

Device artwork cropped for the product: [device-types/](device-types/) (six files, 1200x800 PNG).
EW-1A's source image is cut off at the bottom; its dark blue stripe was copied from the CS-1A panel
in the same source file. Ask the artist for a complete original.

## 0. Fix first: today's screens say things that were not measured

| Where | Problem | Change |
|---|---|---|
| `Alerts.razor` | Always shows "No Current Alerts". It is fixed text. This is the page on the store app's Alerts tab. | Show real active alarms. Until there is data: "Live alarm status is not available here yet. Towers still warn on their own." |
| `MainLayout.razor` | "System Online" with a green dot is fixed text. | Remove. Show last successful update time, or "Not updating". |
| `App.razor` | The reconnect notice is hidden (`display:none`), so a dropped connection leaves old data looking live. | Visible "Not connected. This screen is not updating" banner, with the last update time. |
| `DeviceDetail.razor` | Sensors show "Clear" and voltages show numbers whatever the age of the status. | Show the measurement time; stale becomes Unknown. |
| `DeviceDetail.razor` | `Notes` is shown to everyone. | Signed-in users with access only. |
| `Home.razor` | "Installation Progress / Check Back Soon" banner. | Remove when the command center lands. |
| `App.razor` | Icons load from a CDN; on a weak signal buttons lose their icons. | Inline SVG icons served by the site. |

## 1. Rules

1. **Never "all clear".** The most the product says is "No alarm reported", with how many towers
   were heard from and how many were not.
2. **Old is unknown.** Every reading carries its time. Past the limit it is Unknown, not the last value.
3. **An alarm never disappears by going stale.** A tower last heard alarming stays in alarm, with
   "Last heard 12 min ago. Current state not known."
4. **Real and drill never look alike.** An alarm whose kind is not known is shown as real.
5. **Never colour alone.** Every state has a word, an icon and, for alarm/drill/unknown, a shape or
   border pattern.
6. **Nothing is done until the tower says so.** No optimistic success.
7. **No hover-only and no swipe-only actions.** Everything has a visible button.

## 2. States

### Tower state (highest wins)

| State | Shown when | Word | Icon / map shape | Treatment |
|---|---|---|---|---|
| Flood alarm | real alarm (water or relayed) | Flood alarm | triangle | solid red |
| Alarm | real, non-flood (phone emergency) | Alarm | triangle | solid red |
| Silent alarm | real, siren off | Silent alarm | triangle | solid red, "No siren at the tower" |
| Drill | drill or test | Drill | clipboard / square with "D" | violet, dashed border, diagonal stripes, "Not a real alarm" |
| Offline | known unreachable | Offline | slashed circle | grey |
| Unknown | stale or never reported | Unknown | "?" circle, dashed | grey, dotted border |
| Armed | fresh report, no alarm | Armed | check circle | green outline |

**Fault** (amber diamond) is a second badge beside the state, not a state: a tower can be armed with
a low battery. "Health incomplete" means some check has no result.

### Health values

`OK` (measured) · `Fault` · `Not measured` (no reading) · `Not checked` (no self-test result) ·
`Cannot be measured` · `Not fitted` (grey dash, from the type's capabilities) · `Unknown` (stale or
capability not yet defined). Only `OK` is green. A voltage is printed only if measured.

### Staleness

The limit is not decided. It depends on how often towers report, which is not defined yet. Put it in
server configuration (per device type), apply it in the API so every caller agrees, and print the
age everywhere. The mockups assume 30 minutes. **Owner decision needed.** For `/api/devices`, stale
towers return the existing `Unknown (0)`; do not add enum values (store app contract).

### Cause of an alarm

Show kind (real or drill) and cause separately.

| Cause | Text |
|---|---|
| Own sensor | "Water detected at this tower" (list: "Water at tower") |
| Relayed | "Triggered by another tower: RS-014 Hunt Crossing" (list: "Triggered by RS-014") |
| Relayed, source unknown | "Triggered by another tower (which one is not reported yet)" |
| Phone | "Started from a phone" plus, for that family's administrators only, person and phone details |
| Test | "Test from a technician" |
| Not received | "Cause not received yet" |

This needs kind, cause, source tower and incident ID on the event (phase 4). `AlertEvent` has none
of them today. A relayed alarm from a phone drill stays a drill on every tower.

**Clearing** clears the family. A tower that has not confirmed stays in alarm with "Clear not
confirmed".

### Page states

| State | Shows |
|---|---|
| Loading | "Loading tower status… Status is not known yet." No counts, no summary. |
| Error | "Could not load tower status. This does not mean there are no alarms." Retry. No counts. |
| Offline / circuit lost | Banner on top of the last data, header says "Not updating". |
| Empty (no grants) | "No towers in your account yet" + how to get access + public map. |
| Empty (filter) | "No towers match" + Clear filters. |
| Refused | "You do not have access to this." (audited by the API) |
| Not found | "Tower not found" with a link that keeps `shell=mobile` (fixes the known bug). |
| Saving | Button disabled with "Saving…"; success only after the API confirms. |

## 3. Information architecture

```
Overview (command center)   /
Towers                      /towers  (/devices kept as alias)
  Tower detail              /device/{id}      (frozen route)  #health #events #maint #loc
Map                         /map
Alarms                      /alerts  (/alarms kept)     active + history
  Incident                  /incidents/{id}
Manage
  Areas                     /areas, /areas/{id}
  Families                  /families, /families/{id}
  Maintenance               /maintenance
  Users & access            /users, /users/{id}
  Device types              /device-types
  API clients               /api-clients, /api-clients/{id}
  Audit log                 /audit
Account                     /account  (sign in, sign up, reset, delete account, my alerts)
More (menu page)            /more
```

Keep `/locations` working (it becomes the public list of families).

**Never put `/device/{guid}` inside any other URL** (for example `/device/{id}/edit`): the app
intercepts it and opens the plain detail modal. Edit screens go under `/towers/{id}/…`.

### Navigation by width

| Mode | Width | Navigation |
|---|---|---|
| Desktop | 1100px and up | labelled rail 232px, "Manage" group |
| Tablet | 700–1099px | rail 88px, icon over label; single content column (master/detail keeps two) |
| Phone | under 700px | bottom bar: Overview, Towers, Map, Alarms, More |
| In app (`shell=mobile`) | any | **no web bottom bar or rail** (the app has its own tabs). Header: Back, page title, "Updated hh:mm", Menu. Menu lists every destination the user may open. |

Show only destinations the user may use. A screen reached without permission says so; it is not a
blank page.

## 4. Screens by role

Community = signed out or no plan. Personal = Personal Alerts. Ent = Enterprise administrator or
owner. Viewer = area or family viewer. RS = River Sentry admin. A feature needs a plan **and** a grant.

| Screen | Community | Personal | Ent | Viewer | RS |
|---|---|---|---|---|---|
| Overview | public map, public alarms | + my places first | my families, health summary | granted areas/families | everything |
| Tower list / map / detail | status, activation, maintenance history | same | + health, events, diagnostics | + health and history | all |
| Maintenance add / delete | – | – | own towers | – | all |
| Alarms and history | active | active, my subscriptions | + drill history and reports | history for grants | all |
| Alert subscriptions | – | yes | yes | – | – |
| Manual activation / drill (later) | – | – | yes, with multi-factor | – | – |
| Areas, families | – | – | own family | read | manage |
| Users & access | – | – | own family: viewers (admin), administrators (owner) | – | all |
| Device types | – | – | – | – | yes |
| API clients | – | – | – | – | yes |
| Audit log | – | – | own family (if wanted; open question) | – | yes |
| Account | sign in / up | yes | yes | yes | yes |

Public views never include owner name, phone, email, address, Wi-Fi name, IP address, notes, phone
details, or private residential devices (RG-1A).

### Screen notes

- **Overview** (`/`, and `/monitor`, which is the same page; `?view=wall` for a large screen). The map
  fills the screen, with the river and creeks drawn from `wwwroot/data/river.json` (OpenStreetMap, with
  attribution). Over it: one alarm panel (real first, then drill, then simulation, never merged; where,
  since when, how many warned) and the counts by state (each a filter; exclusive, in the order of
  `Condition.All`, the same as the tower list; River Guards counted separately and said so). Beside it,
  or in a bottom sheet under 1000px: who was warned and when, the towers, following, incidents.
  An alarm from a tower not heard lately says its current state is not known, and keeps the alarm colour.
  The released store app (`?shell=mobile` without `appv`) keeps the earlier Overview and monitor (`ReleasedOverview`, `ReleasedMonitor`).
- **One count.** The line under the header, the Overview and the tower list are counted from one reading
  per visitor (`TowerBoard`), by the same rule, so they cannot differ: towers and River Guards counted
  apart and both said; an alarm counts as alarm however it was reported. The released store app keeps
  its own counting.
- **Armed, not monitored.** A model that does not report is grey with that wording (`TowerStatus`,
  `StateBadge`), has its own count and map marker, and is never counted or coloured as confirmed Armed.
- **Made-up alarms are counted apart** (`Condition` "sim"): the red Alarm count, chip and map label hold real
  alarms only.
- **Opening view.** All towers; with a real alarm, the alarming towers and their families.
- **Flood playback.** Under the map during an alarm and for past ones still stored: families light up in
  the order warned. Looking back is framed and labelled "REPLAY ... Not the current state", with "Back
  to live". A new real alarm ends a replay, and while a real alarm is on only real events can be
  replayed. With reduced motion there is no Play button; previous, next and the slider give the same.
- **Tower list.** Grouped by family, alarms first. Table on desktop, stacked rows below 1100px.
  Search, area filter, state chips with counts.
- **Map.** Marker shape differs by state. Every marker has a text label for screen readers and a
  list equivalent. Tap area at least 44px even when the symbol is smaller. Cluster never hides an
  alarm: with an alarm or drill inside, a cluster takes that state. Otherwise it looks like most of its towers
  and names how many need checking or are not known, so a few do not read as all broken, nor as fine. Built in `deviceMap.js` and `mapClusters.js` for the website
  (never the released store app): the map opens on real alarms, else demo alarms, else drills, else where most
  towers are; "Zoom to all" shows the rest, and it says how many towers are outside the view. Towers on one
  spot are listed.
- **Tower detail.** Alarm and cause, identity with type artwork and "Heard … ago", section buttons,
  health (only capabilities the type reports), incident timeline with "cloud received" time,
  maintenance, location.
- **Areas / families.** List then detail: members, towers, who has access. A family can be in
  several areas; show them as chips. Adding a family to an area states how many people gain access.
- **Users & access.** List and detail; on phones one at a time. Each grant is a sentence (role, on
  what, what it allows, who gave it, when). Before saving, say in plain words what the person will
  see. Removal is confirmed and says what is lost and what stays. Show missing multi-factor.
  An area grant is view-only until the owner decides otherwise.
- **Device types.** Image, code, name, capability checkboxes with three values: fitted, not fitted,
  not defined. "Private by default" switch. Changing capabilities says how many devices it affects.
- **Maintenance.** Public history is read-only; "Add record" and delete appear only with permission;
  no shared key prompt once sign-in exists. Delete is confirmed.
- **Audit log.** Filter by person, thing, action, date. Row opens old/new values. Read-only,
  newest first, "Load more" rather than infinite scroll. Refused attempts marked with icon and word.
- **API clients.** Name, scopes, areas and families, expiry, last used, revoke (confirmed). The key
  is shown once with a Copy button and a warning. Show the "not a sole warning system" term.
- **Account.** Sign in, sign up, forgot and reset password go to Entra. Delete account is here and
  says what is removed (app stores require it).
- **Activation (not to be built yet).** Separate screen, never a button on a list. Choose drill or
  emergency, see the family and tower count, confirm by typing or press-and-hold with a button
  alternative. Then a per-tower result list: Waiting, Confirmed, Not confirmed. Success is never
  summarised until every tower answers; missing towers are named.

## 5. Platform mobile app

### The released store app (cannot change)

It shows the website only on the Alerts tab (`/alerts?shell=mobile`) and in the tower modal
(`/device/{id}?shell=mobile`); Home and Devices tabs are hidden. So the **Menu button in the shell
header is what makes every web feature reachable** with no store release.

- Keep the test alert sounds on `/alerts` and every `app://` format.
- **Sign-in:** the released app cannot open the system browser and Google refuses embedded web views.
  In it, show public features and "Update the River Sentry app to sign in", not a sign-in that fails.

### Next app build

- Send `?shell=mobile&appv=2` so the site can tell it apart. Add new bridge URLs only (for example
  `app://signin`); sign in through the phone's browser, then open web pages with a one-time code.
- Tabs can then be Map (native), Towers, Alarms, More (all web except Map). Note the bridge name is
  `alarms`, and `SwitchToTab` maps names to fixed indexes: check them if tabs change.
- The native map needs shapes and words that match this design, including Unknown and stale.

### Web rules in the shell

- Always dark (matches native `#0d1117`).
- `viewport-fit=cover` and `env(safe-area-inset-*)` padding.
- In the tower modal the app draws its own ✕ at the top right: keep the header's right 60px empty
  there. Keep the page's Close (`app://close`) too.
- Open a tower from a list with `app://device/{id}`. Blazor's in-page navigation does not raise the
  WebView's navigating event.
- Every internal link keeps `shell=mobile` (one link helper; also remember it for the session).
- The app code has no Android hardware back handling for web history, so every page below a tab has
  a Back button. Verify on a device.
- The app has pull-to-refresh; do not add a second one inside the shell.
- Web audio stays off in the shell; native notifications make the sound.
- No new windows, file downloads or external links in shell pages without checking the app handles
  them.

## 6. Visual tokens

Two themes; dark is default. Contrast was computed from these values (WCAG 2.x). Text needs 4.5:1,
control borders and icons 3:1; all pairs used in the mockups pass.

| Token | Dark | Light | Use | Worst text contrast (dark / light) |
|---|---|---|---|---|
| `bg` | #0d1117 | #f3f5f8 | page | |
| `surface` / `surface2` | #161b22 / #21262d | #ffffff / #eaeef2 | cards / selected | |
| `text` | #f0f6fc | #1f2328 | body | 13.9 / 13.5 |
| `text2` | #b6bfca | #48515c | secondary | 8.1 / 6.9 |
| `control` | #7d8590 | #6e7781 | input and button borders | 4.6 / 4.1 (non-text) |
| `accent` | #79c0ff | #0a53be | links, selected, primary | 7.8 / 6.0 |
| `alarm-fill` + white | #c4161c | #b3141d | real alarm | 6.0 / 6.9 |
| `drill` on `drill-tint` | #cbb2ff / #231a3d | #512a97 / #f3edff | drill | 8.8 / 8.6 |
| `ok` on `ok-tint` | #6fdd8b / #12261a | #116329 / #e6f6ea | armed, OK | 9.4 / 6.6 |
| `fault` on `fault-tint` | #f0c14b / #2e2410 | #744a00 / #fff4d1 | fault, warnings | 9.0 / 7.0 |
| `unknown` on `unknown-tint` | #d0d7de / #262c34 | #3d444d / #e6e9ed | unknown, offline | 9.7 / 8.1 |

`line` (#30363d / #d0d7de) is decoration only; never the only boundary of a control. Red is used for
real alarms and destructive actions only. Today's `--text-muted` (#6e7681 dark, #8c959f light) is
below 4.5:1; stop using it for text.

**Type:** system font. 22px page title, 17px section, 16px body and inputs (stops iOS zooming),
14px secondary, 12px only for tab labels and the header time. Use rem so phone text size settings
work. Tabular figures for times.

**Touch and layout:** controls at least 48x48px with 8px between; list rows 56–64px; 4px spacing
grid; card radius 12px; no sideways scrolling down to 320px; visible focus ring; skip link; alarm
banner is `role="alert"`. Motion is not needed to understand anything; no flashing.

## 7. Components, in build order

Put them in `RiverSentry.UI.Shared`.

| Order | Component | Notes |
|---|---|---|
| 0 | Fixes in section 0 | small, independent of sign-in |
| 1 | Tokens CSS, icon set | replaces the two token sets in `riversentry-shared.css` |
| 2 | `StatusBadge`, `TimeAgo`, `HealthValue` | one place that decides stale/unknown; unit test every state |
| 3 | `AppShell` layout: rail, bottom bar, shell header and Menu, `ShellLink` | all four modes |
| 4 | `ConnectionBanner`, `PageState` (loading, error, empty, refused) | used by every page |
| 5 | `AlarmBanner` (real / drill, cause) | |
| 6 | `TowerList`, `TowerRow`, `FilterChips` | |
| 7 | `TowerDetail`, `HealthList`, `EventTimeline`, `DeviceImage` | generic image for unknown types |
| 8 | `CommandCenter`, `StateCounts`, `TowerMap` markers | |
| 9 | `Account` / sign-in states | with phase 2 |
| 10 | `MasterDetail`, `GrantEditor`, `ConfirmDialog` | |
| 11 | Areas, families, device types, maintenance, audit, API clients | reuse 4, 6, 10 |
| 12 | Activation | only after owner design review and firmware support |

`DeviceImage`: show the artwork at 160px wide or more (it is a wordmark and unreadable as a
thumbnail); in rows use the type code.

**Browser tests to add with these:** each page at 390x844, 820x1180, 1440x900, with and without
`shell=mobile`: no sideways scroll, targets 48px, alarm and drill text present, a stale tower never
says Armed, a failed load never shows counts.

## 8. Open for the owner

1. Staleness limit (and how often towers report).
2. Does a public visitor see drills? Proposed: yes, clearly marked as drill.
3. Does the public see cause details? Proposed: "Water at tower" / "Triggered by another tower" /
   "Started from a phone", never who.
4. May Enterprise owners read their own family's audit log?
5. May area grants activate or manage? Proposed: no.
6. Store release for sign-in inside the app.
