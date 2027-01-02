# Shared controls: use these, do not copy their markup

Paths are under `src/`. "Planned" controls are named in docs/ui-audit.md; if you need one before it
exists, create it under that name rather than writing the markup again.

| Need | Use | Where |
|---|---|---|
| The page's `h1`, with its icon, actions and "Updated" time | `PageHeader` (`Title`, `Count`, `Actions`) | `RiverSentry.Web/Components/Shared/` |
| Page loading, failed, sign-in, not found, stale | `PageFrame` + `RsPage` base | `RiverSentry.Web/Components/Shared/` |
| Save or action result | `ActionNote` with `RsPage.ActAsync`; `Toast="true"` says a success in the top bar. Never for alarms, faults, errors, long jobs or what a tower has yet to confirm | same |
| Sign-in prompt | `SignInPrompt` | same |
| Tower in a list | `TowerRow` | same |
| Tower picture and type | `DeviceFace`, `TypeImage` | same; `RiverSentry.UI.Shared/Components/` |
| Icon | `Icon` (UI.Shared). `NavIcon` for web rail and drawer only | |
| State badge | `StateBadge` (`State`, `Disabled`, `Disarmed`, `Reports`: false is the grey "Armed, not monitored", `TowerStatus.Unmonitored`); word, style and icon come from `TowerStatus.Look` | `RiverSentry.UI.Shared` |
| Alarm banners, header alarm line | `AlarmBanners` (`NameTowers`, `None`), `HeaderAlarm`; what an alarm is called is in `Words` | `RiverSentry.Web/Components/Shared/` |
| Incidents, tower health | `IncidentList`, `TowerHealthList` | same |
| Map | `DeviceMap`, `RiverMapView` | UI.Shared; Web/Shared |
| Confirm (website pages) | `ConfirmDialog` (use `TypeToConfirm` for the dangerous ones) | UI.Shared |
| Admin table, edit, confirm, history | `RsDataGrid`, `RsColumn`, `RsEditDialog`, `RsConfirmDialog`, `RsHistoryDialog` inside `AdminFrame` + `AdminPage` | `RiverSentry.UI.Admin/Components/`, `RiverSentry.Web/Components/Pages/Admin/` |
| Admin fields | `RsText`, `RsNumber`, `RsDate`, `RsChoice`, `RsCheck`, `RsCheckList` | `RiverSentry.UI.Admin/Components/` |
| Open a tower (app window or web page) | `ShellState.OpenTowerAsync` | `RiverSentry.Web/Services/PageServices.cs` |
| Busy mark beside words; a line saying what is being done | `Spinner`, `BusyNote` | `RiverSentry.Web/Components/Shared/` |
| Form's submit button with "Saving…" | `SaveButton` | `RiverSentry.Web/Components/Shared/` |
| Nothing in a list | `EmptyState` (not on the pages the released store app shows) | same |
| "1 tower", "3 families" | `Words.Count` | same |
| Labelled value in a `.kv` list, "Not recorded" when empty | `Fact` | same |
| Alarm history row with Active / Ended | `AlertRow`; the kind's name is `Words.AlarmKind` | same |
| Search box of a list | `SearchBox` | same |
| Newer / Older pages | `Pager` | same |
| Choosing one of many towers, families or areas | `SearchSelect` (never preselects) | same |
| Record row that opens (icon, name, chevron) | `EntityRow` | same |
| Map colours | `--map-*` tokens | `RiverSentry.Web/wwwroot/app.css` |
| Website look (tokens, cards, buttons) | `RiverSentry.Web/wwwroot/look.css`, every rule under `:root[data-look]` | |
| State words, age, freshness, icon name | `TowerStatus` | `RiverSentry.UI.Shared/Services/` |
| Times and dates | `ClientClock` (`Time`, `When`, `Date`) | `RiverSentry.Web/Services/PageServices.cs` |
| Permission wording | `Words` | `RiverSentry.Web/Components/Shared/Words.cs` |
| CSS | `.btn(.primary) .field .form-grid .actions .filters .chips/.chip .card/.cardhead .pagehead .rows/.row .kv .badge .alert .statebox .dialog` | `riversentry-shared.css` |

Planned: `AdminRecordFrame`.

MAUI (`RiverSentry.Mobile`): colours from `RiverSentry.Mobile.Core/Palette.cs` once the accessibility
branch is merged; no new hex literals in XAML. Blazor and MAUI cannot share control code: share
within each app, and keep token names, patterns and wording the same.
