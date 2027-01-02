---
name: ui-testing
description: Test RiverSentry screens at phone, tablet and desktop sizes with the responsive sweep, and look at the pictures. Use for ANY change to a website page, component, style, dialog, menu, table or wording before calling it done, and when asked whether screens work on mobile, are responsive, or look right at some size.
---

# UI testing: every screen, every size

**A screen change is not done until the sweep passes and someone has looked at the pictures of the screens
changed.** The checks measure; they do not see. A layout can pass them and still be unreadable.

## Run it

Needs SQL Server (LocalDB by default) and Edge. Build first, run one test project at a time.

```powershell
# What CI runs: core sizes, as the administrator.
dotnet test tests/RiverSentry.E2E.Tests --filter "FullyQualifiedName~ResponsiveSweep"

# Everything, with pictures (outside the repository). Takes much longer.
$env:RIVERSENTRY_SWEEP = "full"
$env:RIVERSENTRY_SWEEP_SHOTS = "$env:TEMP\rs-sweep"
dotnet test tests/RiverSentry.E2E.Tests --filter "FullyQualifiedName~ResponsiveSweep"
```

One role only: `--filter "DisplayName~Every_page&DisplayName~role: Admin)"`.

| | CI (default) | `RIVERSENTRY_SWEEP=full` |
|---|---|---|
| Sizes | 320x568, 390x844, 844x390, 768x1024, 1440x900 | also 360x800, 430x932, 962x1142, 1024x768, 1920x1080 |
| Roles | administrator (`RoleScreenTests` covers the others there) | all seven |
| Menus and dialogs | 320x568, 844x390, 1440x900 | also 390x844, 768x1024, 1024x768 |
| Time here | about 10 minutes | about 40 to 50 minutes with pictures |
| Themes | dark; light at 390 and 1440 | dark and light at every size |

Always, in both: Verdana forced (a wide font, so a developer's machine is not kinder than a phone);
text at 200% on a sample of pages; menus, panels and dialogs opened and measured; taps on menus, the
alarm line and a map pin as an iPhone SE, iPhone 13 (upright and on its side) and Pixel 7.

## What it fails on

- The page scrolls sideways, or something is off the screen with no way to scroll to it.
- Text or a control cut off or spilling out of its box; two controls on one another.
- A target under 24px (WCAG 2.5.8). Under 44px on a phone is listed in `<role>-under-44px.txt`, not failed:
  aim for 44 (`RoleScreenTests` holds buttons and navigation to it).
- A table that cannot be read or scrolled.
- The alarm line not wholly on screen (top and scrolled), or its words taller than the line.
- The sticky header taking more than 40% of the screen's height.
- A menu or dialog larger than the screen, scrolling sideways, or with a control that cannot be reached.

## New screens and faults elsewhere

- The sweep walks `AccessibilityTests.Routes`. A new `@page` fails `Every_routed_page_is_checked` until it
  is listed there. A new menu or dialog is added to `Menus_and_dialogs_fit_and_scroll` by hand.
- `Elsewhere` in `ResponsiveSweepTests.cs` holds faults left to other work: pattern and owner, printed not
  failed. It is a debt list, not a way to pass. Delete a line when its fault is fixed.
- Fix faults in CSS under `:root[data-look]` (the released store app must not change; `ReleasedShellTests`).

## Look at the pictures

`sheets/` holds pages of small pictures, one set for each role, theme and size; open them all for the
screens you changed, and at least the 320, 390, 844x390 and 1440 sheets for the rest. Look for: text
squeezed to a few letters a line, large empty space, controls far from what they act on, a map or dialog
that fills a landscape phone, anything that reads as safe when it is not. Say which sheets were looked at.

## What this cannot prove

Every browser here is Chromium (Edge) wearing a device's size and touch. Not tested: iOS Safari and its
moving toolbars, `env(safe-area-inset-*)` under a notch, the on-screen keyboard covering a field, pinch
zoom, real fingers, sunlight, Android WebView inside the apps, or any screen reader. Before a release
that changes layout, open the changed screens on a real iPhone and a real Android phone.
