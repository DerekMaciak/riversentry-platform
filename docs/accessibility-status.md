# Accessibility status (platform)

Target: WCAG 2.2 AA. **No compliance is claimed.** No screen has had a manual audit: nobody has used
any of these screens with a screen reader, and there has been no hand keyboard walk-through.
Rules and test steps: [.claude/skills/accessibility](../.claude/skills/accessibility/SKILL.md). Last updated 2026-12-31.

Methods used so far:

- **axe**: axe-core (`AccessibilityTests`), WCAG 2.0 to 2.2 A and AA rules: signed in as administrator in
  dark and light at phone and desktop sizes; signed out on phone dark and desktop light.
- **reflow**: no sideways scroll at 320 CSS pixels (administrator).
- **read**: the source was read for names, focus, announcements and colour-only state. Not a runtime test.

## Website pages

All 44 routes of 2026-12-31, and `/help`, `/report`, `/issues` and `/issues/{id}` added since, pass **axe** (no violations on 2026-12-31; the added ones on 2027-01-01) and **reflow**, and a new route fails the test until added. What axe saw is the
page as first loaded with the test data: forms, sections and dialogs that open later were not scanned
(except one confirm dialog), and pages opened with no matching record show only "not found".

| Route | Also checked | Open items |
|---|---|---|
| `/`, `/monitor` Overview | `RiverScreenTests`: sizes, sideways scroll, replay by keyboard, reduced motion; not read with a screen reader | 1, 2, 4, 5 |
| `/towers`, `/devices` | read (TowerRow, StateBadge) | 5 |
| `/device/{id}` | | 3 |
| `/map` | read (DeviceMap) | 4, 5 |
| `/river-map` | read (RiverMapView) | 4 |
| `/alerts`, `/alarms` | read (AlarmBanners, sound player) | 1 |
| `/families/{id}/follow` | read (FollowPickerMap) | 3, 4 |
| `/account` | confirm dialog: axe, focus, Escape | 3 |
| `/following`, `/notifications` | | 8 (being changed elsewhere; not read) |
| `/families`, `/families/{id}` | | 3, 7 |
| `/users`, `/users/{id}` | | 3, 8 (grids being changed) |
| `/areas`, `/areas/{id}` | | 3 |
| `/admin`, `/admin/*` (data tables) | scanned by axe as administrator and signed out | 6, 8 |
| `/api-clients` | | |
| `/api-clients/{id}` | scanned as "not found" only | 3, 6 |
| `/help` and the Help / Ask side panel | panel: keyboard open, Escape and focus return (`HelpPanelScreenTests`) | 3 |
| `/tower-keys`, `/tower-keys/{id}` | | 3, 6 |
| `/towers/register`, `/towers/{id}/edit` | | |
| `/audit`, `/events`, `/maintenance`, `/locations`, `/device-types` | | 3 (maintenance) |
| `/remote`, `/triggers`, `/phone-credentials`, `/more` | | 3, 6 (remote, phone credentials) |
| `/Error`, `/not-found` | | |
| `/report`, `/issues`, `/issues/{id}` (added 2027-01-01) | `IssueScreenTests`: axe on an open issue | 3 (new errors are `role="alert"`); not tried with a screen reader |

Sign-in and sign-up pages are Microsoft's (Entra): **not testable here**.

## Shared parts

| Part | State |
|---|---|
| `ConfirmDialog` (UI.Shared) | Fixed: focus starts on Cancel, Tab stays inside, Escape closes. Open: focus does not return to the button that opened it. |
| Map credit links (UI.Shared CSS) | Fixed: were unreadable in the dark theme (1.4.3). |
| `StateBadge`, `TowerRow`, `TriggerCard` states | Read for StateBadge and TowerRow: word, icon and pattern, not colour alone. TriggerCard not read. |
| `AlarmBanners` | `role="alert"`. Open item 1. |
| `MainLayout` menu sheet | Failing (read): item 2. Being changed elsewhere. |
| `NotificationBell` | Has a spoken count. Item 5. Being changed elsewhere. |
| `SimulationBanner`, `DemoControls`, `ShowMore` (development demo) | `DemoScreenTests` runs axe on the demo buttons (empty and flooding), the remove dialog and, during a flood, Overview, Monitor, Alarms and Towers (phone, dark and light); also sideways scroll and control size. Not read with a screen reader. |
| `TowerKeyPanel` confirm dialogs | axe and focus on Cancel for revoke (`AccessibilityTests`). |
| Reconnect and error banners (`App.razor`, `MainLayout`) | Not shown during the tests: not checked by axe. |
| `AccessSection`, `RemotePanel`, `TowerKeyPanel`, `IncidentList`, `TowerHealthList`, `SignInPrompt`, `AdminNoticeBar`, `ChannelNote`, `FollowButton` | axe only where a page showed them. |

## Open items

1. A new alarm is in `role="alert"`, but the block also holds "Heard 2 min ago", which changes: check with a
   screen reader that it announces a new alarm once and does not repeat on every refresh.
2. The in-app menu sheet (`MainLayout`) does not take focus, keep it, or close on Escape (2.4.3).
3. Confirm dialogs return no focus to their opener; inline "Confirm revoke" buttons change without being
   announced (ApiClientDetail).
4. Maps: on the website's tower maps, Tab reaches each pin and group, Enter or Space opens a group, and the
   groups' names say what is in them; `MapGroupingTests` checks this and runs axe on the map. Not tried with a
   screen reader. The follow and river maps are untested. The lists and keys beside the maps are the
   alternative. Reduced motion turns off zoom animation on the tower maps only; dragging still glides.
5. Changes that arrive by themselves (unread count, tower state on screen, monitor tiles) are not announced,
   apart from alarm banners (4.1.3). Decide which should be.
6. Pages and sections reached only after an action were not scanned.
7. `/families/{id}` rename and other forms: error messages not checked by hand.
8. Second pass after the other branches merge: MainLayout, NavItems, NotificationBell, Notifications,
   Following, admin grids.

9. **Text at 200%** (`ResponsiveSweepTests`, a sample of pages at 390 and 1440 wide, browser font size set to
   32px): the faults the sweep found (alarm line cut off, header over the rail, words off screen) are fixed and the
   sweep holds them. Admin tables still break words in narrow columns. Not checked on a real phone.

Not tested at all: NVDA, VoiceOver, TalkBack; hand keyboard walk-through; text spacing (1.4.12);
non-text contrast (1.4.11) of map pins and card edges.

## Phone app (`src/RiverSentry.Mobile`)

Nothing here was run on a phone or emulator. iOS has never been compiled. "Fixed" means fixed in the code of
the platform UI build (`RsPlatformUi`, includes Dev) and compiled, not seen.

**The store build is unchanged**, on purpose. It keeps these failures: Retry (2.5:1), Acknowledge (3.3:1),
map top bar (3.3:1) and copyright line (4.1:1) contrast; round sign "buttons" with no name and 36 to 44 units
in size; a startup warning that cannot scroll with large text; no announcements; dark only.

| Screen | Platform build | Still failing or to check |
|---|---|---|
| Startup warning | Fixed: light/dark, contrast, scrolls with large text, heading | TalkBack / VoiceOver |
| Tabs (Map, Towers, Alarms, More) | Fixed: light/dark | |
| Map (native) | Fixed: light/dark, control names, 48 size, a new alarm count is announced | Pins speak the tower name only, not its state (1.1.1). Pin label contrast not measured. Whether a named border can be activated by a screen reader |
| Towers, Alarms, More (website in the app) | Fixed: the page follows the device's light/dark | The website items above |
| Tower detail window | Fixed: close button named, 48 size | |
| About | Fixed: light/dark, contrast, headings, link hints, logo name | Links are tappable labels, not buttons |
| Waiting and error overlays | Fixed: light/dark, contrast | The error is not announced |
| System dialogs, family picker | Drawn by the system, follow the device | Not checked |
| `MainPage`, `DevicesPage`, `AlertsPage`, `MorePage`, `LocationsPage` | Not shown by the platform build | Locations has an unnamed back sign if ever opened |

Native palette contrast is tested (`PaletteTests`). Android status and navigation bars follow the theme;
Android 15 edge-to-edge and Windows are unverified.
