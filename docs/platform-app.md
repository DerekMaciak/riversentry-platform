# Platform mobile app

`src/RiverSentry.Mobile` builds two different apps from the same source.

| | Store build (default) | Development build (`-p:RsFlavor=Dev`) |
|---|---|---|
| App id / name | `com.riversentry.mobile`, River Sentry | `com.riversentry.mobile.dev`, River Sentry DEV |
| Website and API | production (Release), local (Debug) | DEV, in any configuration |
| Screens | as released: Map, Alerts, About | Map (native), Towers, Alarms, More |
| Sign-in | none | Entra External ID dev tenant, in the phone's browser |
| Output | `bin\<configuration>\` | `bin\dev\<configuration>\` |

`-p:RsPlatformUi=true` alone gives the new screens against **production**. That is for the next store
release and needs: the new website released to production (the old one has no `/towers` or `/more`),
and a production sign-in tenant (until then the app says sign-in is not set up).

## Building

```powershell
# Android development build, installable by hand
dotnet build src/RiverSentry.Mobile/RiverSentry.Mobile.csproj -f net10.0-android -c Debug -p:RsFlavor=Dev -p:EmbedAssembliesIntoApk=true
# Windows development build
dotnet build src/RiverSentry.Mobile/RiverSentry.Mobile.csproj -f net10.0-windows10.0.19041.0 -c Debug -p:RsFlavor=Dev
```

A store build is the same command without `-p:RsFlavor=Dev`. `-p:RsPlatformUi=true` shares `bin` and `obj` with
the store build, so delete both folders before building one after the other.

## How it works

- Every page but the map is the website, opened with `?shell=mobile&appv=2`. The released app sends no
  `appv` and sees what it saw before.
- New `app://` calls, only from `appv=2` pages: `signin`, `signup`, `signout`, `about`. The old ones are
  unchanged.
- **Sign-in.** The website's button calls `app://signin`. The app signs in with MSAL in the system
  browser (public client, redirect `msal{client id}://auth`); no password is ever typed into a web view,
  and Microsoft's pages are never loaded in one.
- **Signing the web views in.** The app posts its access token to the website's `/auth/app/code`. The
  website checks it by calling `GET /api/v1/me` and answers with a code that works once, for a minute.
  The web view opens `/auth/app/open` with the code in the `X-RiverSentry-App-Code` header. Neither token
  nor code is in an address, and a link cannot sign anybody in. The web session ends with the access
  token; the app renews it silently. The website never gets the app's refresh token.
- **Slow or no connection.** A web view waits for the website's `/health` and says it is waiting. The
  native map reads every 30 seconds and shows when it last did; after 100 seconds without a read, or for a
  tower not heard from in 30 minutes, the pin is Unknown. An alarm stays. A model with no software (RS-1A)
  never reports: its pin shows what the server says of it while the server is being read.
- Alarm sounds and notifications are the same code as the released app.

The rules that need no phone are in `src/RiverSentry.Mobile.Core`, tested by
`tests/RiverSentry.Mobile.Tests`.

## Limits

- Windows: no sign-in (the app registration has no Windows redirect), and the map tab is the web map.
- iOS: written but never compiled with a Mac or run. The token cache needs the keychain sharing
  entitlement for the app's own id, and the DEV id needs its own provisioning profile.
- The DEV map uses the store app's Google Maps key; it worked on the emulator. If the key is restricted
  to the store app later, the DEV map goes blank.
