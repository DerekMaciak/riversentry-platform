# Mobile App Compatibility Contract

**Status: ACTIVE — do not break anything on this page without a planned mobile store release.**

The River Sentry mobile app (`com.riversentry.mobile`) is published to the App Store / Play Store.
Its production URLs are compiled into the app ([AppConfig.cs](../src/RiverSentry.Mobile/AppConfig.cs)),
so it always talks to whatever is currently deployed to:

- API: `https://riversentry-api.azurewebsites.net`
- Website: `https://riversentry-web.azurewebsites.net`

The API and website can be changed and redeployed freely **as long as everything listed below keeps
working exactly as it does today**. Anything not listed here is not used by the store app and is safe to change.

Store build analysed: version `1.0.0`, build `5`/`6` (commits `9afa7c8` / `dc7032c`, May–June 2026).
Neither build differs from the other in any item below. If an older build is still in use, recheck before relying on this page.

---

## 1. API endpoints the app calls directly

Only **one** endpoint. Its only caller is the native **Map** tab (`MapPage` → `ApiDeviceService` → `RiverSentryApiClient`).

| Method | Route | Auth | Response |
|---|---|---|---|
| `GET` | `/api/devices` | none (no headers, no token) | JSON array of `DeviceDto` |

The app keeps its own compiled copy of `DeviceDto` and the `DeviceState` enum. Rules for this response:

- **Do not** rename, remove, or change the type of any existing `DeviceDto` property.
  The map uses `id`, `name`, `latitude`, `longitude`, `state`, `familyName`. Treat every field as frozen.
- **Do not** change JSON casing (camelCase) or switch enums to strings. `state` is serialized as an **integer**.
- **Do not** change the numeric values of `DeviceState` (0 Unknown, 1 Armed, 2 AlarmWater, 3 AlarmUpstream,
  4 AlarmSilent, 5 AlarmDrill, 6 Offline). Adding a new state value is risky: the app has no pin/colour for it.
- **Do not** require authentication, API keys, or new headers on this route.
- **Do not** move it, wrap the array in an envelope object, or page it.
- `notes` is always `null` on anonymous routes (since 2026-12-29): notes can hold private details. The property
  stays, with the same type. The app does not read it.
- **OK:** adding new properties to `DeviceDto`. The app ignores unknown fields. `reportsState` (false for
  RS-1A) was added this way.
- **Meaning, not shape (2026-12-29):** a reporting tower that has never reported is `state` 0 (Unknown) and
  `isOnline` false; RS-1A stays 1 (Armed). New towers are listed only once registered
  ([tower-identity.md](tower-identity.md)). The current app shows the word "Unknown" on cards and detail, but
  its Android and iOS map pins draw state 0 as white text on a white badge, so the label cannot be read
  there: fixing that needs a store release.
- **Meaning, not shape (2026-12-30):** a tower disabled by River Sentry is `state` 6 (Offline; 0 once a timed
  disable ends and nothing newer is heard), `isOnline` false, and `name` ends in ` (DISABLED)`
  ([remote-commands.md](remote-commands.md)).
- **OK:** adding new endpoints or new routes (for example `/api/v2/...`).

## 2. Website pages the app displays (inside WebViews)

The app opens these URLs with `?shell=mobile` appended. The website must keep serving them with
the mobile layout (no nav rail and so on: see `MainLayout.razor`, `Home.razor`, `DeviceDetail.razor`,
`AlarmSoundPlayer.razor`, `WebAlarmAudioService.cs`).

| URL | Where in the app | Status |
|---|---|---|
| `/alerts?shell=mobile` | **Alerts** tab | visible, actively used |
| `/device/{guid}?shell=mobile` | Device detail modal (tap a map pin) | visible, actively used |
| `/?shell=mobile` | Home tab | tab hidden. Can still be opened via the `app://tab/home` bridge |
| `/devices?shell=mobile` | Devices tab | tab hidden. Can still be opened via `app://tab/devices` |
| `/locations?shell=mobile` | Locations page | not reachable in the store build (More tab is commented out) |

Rules:
- Keep these routes (`/alarms` is also an alias of `/alerts`) and the `shell=mobile` behaviour working.
- **Any** link or navigation inside a WebView to a URL containing `/device/{guid}` is intercepted by the app
  and opens the native device-detail modal. Don't reuse that URL pattern for something else.
- Keep Blazor Server's SignalR timeouts tuned for mobile (`KeepAliveInterval` 30s, `ClientTimeoutInterval` 2 min
  in `RiverSentry.Web/Program.cs`).
- Page content, styling and the API calls the website makes server-side can change freely, because the website and API deploy together.

## 3. Web → app bridge (`app://` URLs)

The website talks to the native app by navigating to `app://...` URLs, which `AppWebView.OnNavigating`
intercepts. Today these are produced by `RiverSentry.Web/Components/App.razor`
(`sendNativeNotification`, `stopNativeNotification`, `switchNativeTab`), `DeviceDetail.razor` and `Devices.razor`.
The JS function names can change. **The URL formats cannot:**

| URL | Native action |
|---|---|
| `app://close` | Close the current modal (device detail "back") |
| `app://device/{guid}` | Open device-detail modal |
| `app://notification/water?device={name}` | Local water-alarm notification + sound |
| `app://notification/upstream?device={name}` | Local upstream-alarm notification + sound |
| `app://notification/test` | Test alarm |
| `app://notification/stop` | Stop alarm sound/vibration |
| `app://tab/{home\|map\|devices\|alarms\|more}` | Switch tab (`map` also accepts `?family={name}&deviceId={guid}`) |

Note that the tab name is `alarms`, not `alerts`. The app maps tab names to fixed indexes.

## The platform app (not yet in the stores)

The next build ([platform-app.md](platform-app.md)) opens pages with `?shell=mobile&appv=2` and adds
`app://signin`, `app://signup`, `app://signout` and `app://about`. The website sends these only to
`appv=2` pages. Everything above stays as it is for the released app.

Light and dark: the released app's pages (`shell=mobile` without `appv=2`) are always dark. Browser and
`appv=2` pages follow the device setting. A native app whose own bars stay dark will not match a light page.

## 4. Hosting

- Keep both Azure hostnames above. Don't rename the App Services or remove HTTPS on them.
- Changing what runs behind them (deploy slots, scaling, a new database) is fine as long as sections 1–3 behave the same.

---

## How to change things safely

- **Add, don't change:** new endpoints, new DTO fields and new pages are always safe.
- **Need a different shape?** Create a new route (e.g. `/api/v2/devices`) and leave the old one in place.
- **Before deploying API/website changes**, check them against sections 1–3. A quick smoke test:
  - `GET /api/devices` returns the same fields as before.
  - `/alerts?shell=mobile` and `/device/{id}?shell=mobile` render the mobile layout.
- **Upcoming work that must respect this contract:** tower ingest endpoints, alert acknowledge, push notifications
  and user accounts are all new routes. They must not add auth to `/api/devices` or change the pages above.

## Lifting this restriction

When a new mobile build ships, update this file. List what the new build uses and decide when enough users
have upgraded to retire the old contract. Until then, both old and new must work.
