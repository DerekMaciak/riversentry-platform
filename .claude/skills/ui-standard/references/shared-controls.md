# Shared controls: use these, do not copy their markup

Paths are under `src/`. "Planned" controls are named in docs/ui-audit.md; if you need one before it
exists, create it under that name rather than writing the markup again.

| Need | Use | Where |
|---|---|---|
| Page loading, failed, sign-in, not found, stale | `PageFrame` + `RsPage` base | `RiverSentry.Web/Components/Shared/` |
| Save or action result | `ActionNote` with `RsPage.ActAsync` | same |
| Sign-in prompt | `SignInPrompt` | same |
| Tower in a list | `TowerRow` | same |
| Tower picture and type | `DeviceFace`, `TypeImage` | same; `RiverSentry.UI.Shared/Components/` |
| Icon | `Icon` (UI.Shared). `NavIcon` for web rail and drawer only | |
| State badge | `StateBadge` (to be extended, see audit) | `RiverSentry.UI.Shared/Components/` |
| Alarm banners, header alarm line | `AlarmBanners`, `HeaderAlarm` | `RiverSentry.Web/Components/Shared/` |
| Incidents, tower health | `IncidentList`, `TowerHealthList` | same |
| Map | `DeviceMap`, `RiverMapView` | UI.Shared; Web/Shared |
| Confirm (website pages) | `ConfirmDialog` (use `TypeToConfirm` for the dangerous ones) | UI.Shared |
| Admin table, edit, confirm, history | `RsDataGrid`, `RsColumn`, `RsEditDialog`, `RsConfirmDialog`, `RsHistoryDialog` inside `AdminFrame` + `AdminPage` | `RiverSentry.UI.Admin/Components/`, `RiverSentry.Web/Components/Pages/Admin/` |
| Admin fields | `RsText`, `RsNumber`, `RsDate`, `RsChoice`, `RsCheck`, `RsCheckList` | `RiverSentry.UI.Admin/Components/` |
| State words, age, freshness, icon name | `TowerStatus` | `RiverSentry.UI.Shared/Services/` |
| Times and dates | `ClientClock` (`Time`, `When`, `Date`) | `RiverSentry.Web/Services/PageServices.cs` |
| Permission wording | `Words` | `RiverSentry.Web/Components/Shared/Words.cs` |
| CSS | `.btn(.primary) .field .form-grid .actions .filters .chips/.chip .card/.cardhead .pagehead .rows/.row .kv .badge .alert .statebox .dialog` | `riversentry-shared.css` |

Planned: `AlarmBanner`, `AlarmEventRow`, `OpenTowerAsync`, `EmptyState`, `SaveButton`, `Pager`,
`SearchBox`, `EntityRow`, `Fact`, `AdminRecordFrame`, `Words.Count`, `Words.Alarm`.

MAUI (`RiverSentry.Mobile`): colours from `RiverSentry.Mobile.Core/Palette.cs` once the accessibility
branch is merged; no new hex literals in XAML. Blazor and MAUI cannot share control code: share
within each app, and keep token names, patterns and wording the same.
