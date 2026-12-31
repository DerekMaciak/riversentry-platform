---
name: accessibility
description: Check and keep RiverSentry screens to WCAG 2.2 level AA. Use when adding or changing any screen, component, dialog, colour, animation, alarm display or message in the website (Blazor) or an app (.NET MAUI), when asked about accessibility or disability standards, or before saying anything about compliance. Never claim compliance without a manual audit.
---

# Accessibility: WCAG 2.2 level AA

The target is [WCAG 2.2](https://www.w3.org/TR/WCAG22/) levels A and AA. RiverSentry is life-safety
equipment: a person who cannot see, hear the screen reader say, or reach an alarm may not act on it.
State per screen: `docs/accessibility-status.md`.

## Hard rules

- **Never claim compliance or conformance.** Say what was checked and how. Automated tools find only
  part of the problems; a claim needs a manual audit of every screen, keyboard and screen reader.
- **Never show an alarm, drill, fault or "not known" by colour alone** (1.4.1): a word, plus an icon or pattern.
- **Nothing flashes more than three times in any one second** (2.3.1, level A). Prefer no flashing.
- A new screen is added to `docs/accessibility-status.md` and, on the website, to the axe sweep.

## Life-safety

- A new alarm is announced by a screen reader without the person moving to it (4.1.3):
  `role="alert"` on the website, `SemanticScreenReader.Default.Announce` in MAUI. Announce the change once,
  not every refresh.
- Alarm controls are large: 48 by 48 here (the AA floor, 2.5.8, is 24 by 24 CSS pixels).
- Sound is never the only signal, and vibration or colour is never the only signal.
- Text scales to 200% without loss (1.4.4); a fixed height must not cut off an alarm line.
- Motion respects the reduced-motion setting (2.3.3 is AAA; we do it anyway). An alarm stays legible
  with animation off.
- Plain language: say what happened, where, and what is not known. Short sentences, no codes alone.

## Blazor checklist

- [ ] One `h1`, headings in order; `<PageTitle>` names the page (2.4.2, 1.3.1).
- [ ] Real `button` and `a`, never a clickable `div` (2.1.1, 4.1.2). Icon-only controls have `aria-label`;
      a visible label is part of the accessible name (2.5.3).
- [ ] Every input has a `label`; errors say what and how to fix, and are announced (3.3.1, 3.3.3, 4.1.3).
- [ ] Focus is visible (2.4.7) and not hidden under sticky bars (2.4.11).
- [ ] Dialogs and sheets: focus moves in, stays in, Escape closes, focus returns (2.4.3, 2.1.2).
- [ ] Text 4.5:1, large text 3:1 (1.4.3); control edges, icons, focus ring 3:1 (1.4.11). Both themes.
- [ ] No sideways scroll at 320 CSS pixels (1.4.10); survives extra text spacing (1.4.12).
- [ ] Maps: everything a pin says or does is also in a list or key; dragging has a tap alternative (2.5.7).
- [ ] Sign-in allows paste and password managers (3.3.8); nothing asks twice for the same thing (3.3.7).
- [ ] `RiverSentry.UI.Shared` is used by the released mobile app: say so when a change there alters behaviour.

## MAUI checklist

- [ ] Tap targets are `Button`s. A `Border` or `Label` with a `TapGestureRecognizer` is not reliably a
      button to VoiceOver or TalkBack.
- [ ] Icon-only controls and meaningful images have `SemanticProperties.Description`; section titles have
      `SemanticProperties.HeadingLevel`.
- [ ] `MinimumHeightRequest`, not `HeightRequest`, around text; pages scroll when text is large;
      `FontAutoScalingEnabled="False"` only where the text is already large (say why).
- [ ] Contrast as above, for every `TextColor` on what is behind it, in each theme the app has.
- [ ] New errors and alarms are announced.
- [ ] Platform phone app: the store build must look and behave as released unless the owner says otherwise
      (`PlatformUi/Look.cs`, `PlatformUi/Accessible.cs`).

## Test

1. **Automated** (website): `dotnet test tests/RiverSentry.E2E.Tests --filter AccessibilityTests` runs
   axe-core on every routed page (themes, phone and desktop, 320 px reflow). A new `@page` fails until
   listed. `RiverSentry.Mobile.Tests` checks the native palette's contrast. Set
   `RIVERSENTRY_A11Y_REPORT=<folder>` to keep the findings. axe does not judge focus order, announcements,
   wording, maps, or anything not on screen when it runs.
2. **Keyboard** (website, Windows apps): Tab, Shift+Tab, Enter, Space, Escape, arrows. Everything reachable,
   focus always visible, no trap, dialogs return focus.
3. **Screen reader**: NVDA (web, Windows), VoiceOver (iOS), TalkBack (Android). Trigger a drill and listen.
4. **Settings**: text at 200% / largest, reduced motion, light and dark, greyscale (colour-alone check).
5. Record per screen in `docs/accessibility-status.md`: what was checked, by which method, what still fails.
   "Code read" is not "tested with a screen reader"; say which.
