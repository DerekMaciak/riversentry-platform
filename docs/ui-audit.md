# UI audit: duplication, consistency and the visual refresh

Read from `claude/admin-grid` (c4d1878) on 2026-12-31. Line numbers move after the branch merge:
check them before editing. Paths are under `src/RiverSentry.Web/Components/` unless shown.
Effort: S under half a day, M one to two days, L more. Standard: `.claude/skills/ui-standard/`.

## Done on `claude/ui-refresh` (2026-12-31)

- #1 alarm banner and wording: Monitor uses `AlarmBanners`; the header line uses the same words. A
  high-water alert is no longer called a flood alarm on Monitor or in the header.
- #2 `TowerStatus.Look` and `StateBadge`; #7 `OpenTowerAsync`.
- #3 and #4: the data tables are now the only list and edit screens for device types, licensed clients and
  the audit log, and for users, families and areas as far as River Sentry administrators go (others keep
  their short lists). Old addresses redirect. Kept: every detail page, towers, registering, trigger towers.
- #10 only for licensed client keys and webhooks.
- #9 `SaveButton`, #11 `Words.Count` and #12 `EmptyState`: started, not everywhere.
- Phase 2 A: `wwwroot/look.css`, website only, proven by `ReleasedShellTests`.

## Done on `claude/ui-cleanup` (2026-12-31)

- #6 `AlertRow` and `Words.AlarmKind`; #11 `Words.Count` for plain counts (whole sentences keep their own words);
  #13 `Pager`; #14 `SearchBox`; #15 `EntityRow` (More and Overview keep their own rows); #16 `Fact`.
- #9: `SaveButton` was already the only "Saving…" submit button. #12: the page-level empty lists use `EmptyState`.
- #10: `TowerKeyPanel` asks with `ConfirmDialog`.
- Tower page: administrator cards last, cards flow in columns, "Tower details", "Water sensor", voltages to one
  decimal (the released app keeps its words and order). Tower edit and register forms are in titled sections.
- Audit log date fields are drawn like the other filters. Map pin colours are `--map-*` tokens.

Open: #5 (`AdminRecordFrame`), #8 (status word lists), `RemotePanel`'s own confirm, #17 (reload and polling base),
#18 (MAUI palette), tabs on the tower page, and the follow list split.

**Constraint for all of it:** the released store app loads the production website (`?shell=mobile`
without `appv`) and renders `RiverSentry.UI.Shared` components and CSS. Refactors must not change
what it shows (`docs/mobile-app-compatibility.md`, `docs/platform-app.md`).

## Duplication, by value

| # | What is duplicated | Where | Shared control | Effort |
|---|---|---|---|---|
| 1 | Alarm model and banner built three times plus the header line. Wording differs ("DRILL, not a real alarm" / "DRILL: not a real alarm"; Monitor calls a high-water alert "FLOOD ALARM", AlarmBanners "HIGH WATER ALARM") | `Shared/AlarmBanners.razor:7-25,32-95`; `Pages/Monitor.razor:35-57,374-415`; `Pages/TowerDetail.razor:14-27`; `Shared/HeaderAlarm.razor` | One alarm model service and `AlarmBanner` | M |
| 2 | State word, class and icon rules written per page | `Pages/Monitor.razor:300-313`; `Services/TowerData.cs` (TowerView); `Shared/TowerRow.razor:57`; `Pages/Monitor.razor:184`; `UI.Shared/Components/StateBadge.razor` (used only by DeviceMap) | Extend `StateBadge` (optional word, class, icon; default output unchanged); one rule for disarmed and disabled | M |
| 3 | Two sets of record screens: hand pages and admin tables | `Pages/{Areas,AreaDetail,Families,FamilyDetail,Users,UserDetail,DeviceTypes,Audit,ApiClients,ApiClientDetail}.razor` and `Pages/Admin/*Table.razor` | Owner to choose which stays; then redirect the other routes. Keep what only the old page does | L |
| 4 | Lists that must match and do not: audit "Things" (the old page has fewer, so shows raw names); device capability list | `Pages/Audit.razor:103,157` and `Pages/Admin/AdminPage.cs:127,137`; `Pages/DeviceTypes.razor:71-137` and `Pages/Admin/DeviceTypeTable.razor:68-118` | One list each (goes away with #3) | S |
| 5 | Six admin tables repeat the same edit, confirm and history block and save flow | `Pages/Admin/{ApiClient,Area,DeviceType,Family,Tower,User}Table.razor` (RsEditDialog / RsConfirmDialog / RsHistoryDialog) | `AdminRecordFrame` fed by `AdminPage` | M |
| 6 | Alarm history row with Active/Ended badge and type words | `Pages/Alerts.razor:63-66`; `Overview.razor:82-84`; `TowerDetail.razor:295-298`; type words also `Monitor.razor:411`, `AlarmBanners.razor:85-86` | `AlarmEventRow`, `Words.Alarm` | S |
| 7 | "Open the tower": bridge in an app, navigate on the web | `AlarmBanners.razor:97`; `IncidentList.razor:80`; `Events.razor:237`; `Notifications.razor:119`; `Monitor.razor:423`; `TowerRow.razor:22` | `ShellState.OpenTowerAsync` | S |
| 8 | Status-to-class and status-to-word switches, two PathWord lists with different casing ("APPLIED") | `FollowList.razor:383-424`; `TowerHealthList.razor:39-44`; `RemotePanel.razor:256-262`; `Events.razor:171-176`; `Notifications.razor:78-83` | Word lists beside `TowerStatus`; `Words` | M |
| 9 | Save button with "Saving…" (15 places) | e.g. `ApiClients.razor:60`, `AreaDetail.razor:59,77`, `Areas.razor:36`, `Families.razor:37`, `Maintenance.razor:114`, `TowerEdit.razor:41`, `AccessSection.razor:59` | `SaveButton` | S |
| 10 | Three ways to confirm something dangerous: dialog, press twice, inline alert with typing | `ApiClientDetail.razor:52`; `Shared/TowerKeyPanel.razor:22,37`; `Shared/RemotePanel.razor:105-125` | `ConfirmDialog` (with `TypeToConfirm`) | M |
| 11 | "N tower(s)" plural logic (30+ places) | e.g. `Areas.razor:21`, `Families.razor:22`, `IncidentList.razor:48,59`, `Overview.razor:127,217-229`, `Towers.razor:138` | `Words.Count(n, "tower")` | S |
| 12 | Empty states written inline in three different styles | `Areas.razor:11`, `ApiClients.razor:69`, `Events.razor:65`, `Notifications.razor:23`, `Monitor.razor:163`, `Towers.razor:58-59`, `Users.razor:17`, `Overview.razor:20` | `EmptyState` | S |
| 13 | Pagers: Newer/Older and Load more | `Events.razor:106`; `Notifications.razor:56`; `Audit.razor:95`; `Users.razor:44`; also `NotificationFeed` on `claude/notification-center` | `Pager` | S |
| 14 | Search boxes with their own labels and events | `Families.razor:8`, `FollowList.razor:106`, `Monitor.razor:80`, `Towers.razor:20`, `Users.razor:11` | `SearchBox` | S |
| 15 | Icon + name + chevron record rows | `Areas.razor:13`, `Families.razor:14`, `Users.razor:19,52`, `ApiClients.razor:71` | `EntityRow` | S |
| 16 | Label/value pairs with "Not recorded" repeated; very long pages | `TowerDetail.razor:115-378` (535 lines); `FollowList.razor` (425); `Monitor.razor` (426) | `Fact`; split by tab | M |
| 17 | Location-change subscribe/dispose and polling loops | `HeaderAlarm.razor:51`, `AccountMenu.razor:70`, `AdminNoticeBar.razor:50`, `MainLayout.razor:102`; `RemotePanel.razor:375-396` | Base component for "reload on navigation"; `RsPage.RefreshEvery` | M |
| 18 | MAUI pages hard-code a second dark palette that differs from the web | `src/RiverSentry.Mobile/Pages/*.xaml`, `AppShell.xaml`, `Controls/AppWebView` | `Mobile.Core/Palette.cs` (arrives with `claude/accessibility`); store build keeps its look | M |

## What looks unprofessional today

- Top bar is the same grey as the cards; in light theme the logo sits on a dark plate (`wwwroot/app.css:2-6`).
- Neutral code-editor greys; no brand colour beyond link blue.
- Selected style differs: tile in the rail, inset bar in the menu sheet, search results and monitor rows (`app.css`).
- Two icon sets side by side (`Icon` hand drawn, `NavIcon` outline).
- Page heads vary: some `.pagehead` with actions, some bare `h1`; titles in mixed case ("Device Info", `TowerDetail.razor:114`); "Water Witch 1" (`TowerDetail.razor:140`); voltages shown to 1 and 2 decimals (`:150-151`).
- Map and marker colours are fixed hex outside the tokens (`app.css:212-251`); three different overlay dims.
- One inline style (`Pages/Locations.razor:18`).

## Phase 2: visual refresh, through tokens and shared controls only

Order: **A** tokens and scoping, **B** shared controls (table above), **C** screens. No page gets its
own styling.

**A. Foundation (M).** Add the tokens in `references/visual-standard.md` (brand, surfaces, spacing,
radius, shadow, motion). Apply new values only outside the store shell (a class on the root when not
`shell`, or when `appv` is present); the store shell keeps today's values. Top bar `#0a1f3d` in both
themes and remove the light-theme logo plate. Map new tokens into `.rs-mud` (`UI.Admin/wwwroot`).
Screenshot every route in both themes before and after, and the store shell to prove no change.

**B. Controls.** #2, #1, #6, #7 first, then #9, #12, #13, #11, #14, #15, #16. #3 and #5 after the
owner chooses.

**C. Screen by screen**

| Screen | Refresh | Through |
|---|---|---|
| Frame: top bar, rail, drawer, account menu, search, bell | Brand bar; one selected style; one scrim | `app.css`, `MainLayout`, `AccountMenu`, `ModuleSearch`, `NotificationBell` |
| Overview | Alarms first; metric cards with tabular numbers; cards with shadow-1; 24px between sections | `AlarmBanner`, `AlarmEventRow`, `EmptyState`, `.card` |
| Monitor (and wall) | Same banner; metric tiles match Overview; rows use shared badge and selected style | `AlarmBanner`, `StateBadge`, `.counts` |
| Towers, Locations | Search and chips bar; consistent row; empty state | `SearchBox`, `TowerRow`, `EmptyState` |
| Tower detail | Identity header; underline tabs; facts in cards; plain names; actions apart | `Fact`, `StateBadge`, `AlarmBanner`, `ConfirmDialog` |
| Tower edit, Register tower, Trigger towers, Maintenance | Sectioned one-column form | `.form-grid`, `SaveButton`, `ActionNote` |
| Map, River map, Follow list, Following | Map colours from tokens; legend and chips alike; follow list split | `DeviceMap`, `RiverMapView`, `FollowButton` |
| Events, Notifications, Alerts | One event row and pager. Alerts keeps its store-app behaviour and sounds | `AlarmEventRow`, `Pager`, `EmptyState` |
| Remote, tower keys and history, Phone credentials | One confirm pattern; neutral destructive buttons (red only for alarms) | `ConfirmDialog`, `.btn` |
| Admin tables | Header row, density, phone cards, tabs underlined | `RsDataGrid`, `AdminFrame`, `rs-admin.css` |
| Areas, Families, Users, Device types, API clients, Audit (old pages) | Do not restyle by hand: retire or share (#3) | `RsDataGrid` |
| Account, More, sign-in prompts, Not found, Error | Cards and status boxes | `PageFrame`, `SignInPrompt`, `.statebox` |
| Platform app (MAUI) screens | Same colours, type and spacing | `Palette`, shared styles |

`.btn.danger` uses the alarm colour today; the standard makes destructive buttons neutral (in the new
look only).
