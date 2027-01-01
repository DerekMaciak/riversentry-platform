# Website UI test, 2027-01-01

Branch `claude/ui-test-fixes`, from `dev` at 99f9693. The website and API ran on one PC (Testing sign-in,
a throwaway database, demo data with the flood on and off), driven by Playwright in Edge, with screenshots
looked at by eye. The dev site was checked signed out only. This is not a claim of WCAG conformance, and
nothing here was tried on a real tower, a real phone or a real screen reader.

Screenshots are outside the repository, in the tester's scratch folder `uitest\shots\`; names below.

## Coverage

| Area | What was done | Result |
|---|---|---|
| Dev site, signed out | Main pages, unknown address, app view; desktop dark, phone light | Pass |
| Routes | About 50, including bad ids, for signed out, no access, viewer, family administrator, owner, area viewer, technician, River Sentry administrator | Two failures, fixed (1, 2) |
| Links | 126 distinct link shapes followed (sign-in links listed, not followed) | Pass; one made-up user id from the crawl says "Account not found", as it should |
| Layouts | Phone, tablet, desktop, 320 px; light and dark | No sideways scrolling |
| Forms | Register tower, edit tower, maintenance, grants, areas, families, device types, licensed client (create, key once, revoke key), family website and phone | Failures fixed (3); others pass |
| Filters, search, sort, pager | Towers, events and CSV download, audit, users, admin towers, locations, notifications tabs | Events dates failed, fixed (4) |
| Dialogs | Open, Escape, Cancel, double click, typed DELETE, account delete | Focus return failed, fixed (5) |
| Keyboard | Tab order, Ctrl+K search, bell, phone menu, dialogs | Pass after fix 5 |
| API not reachable | Every page, signed out and in | Pass: "Could not load this page", never "all clear" |
| Demo flood | Play and stop; banners, overview, monitor, large screen view, notifications | Marked SIMULATION everywhere; counts disagree (below) |
| Back and refresh | Towers filter, events, theme, rail pin | Pass, except search text (below) |

## Fixed

1. **Critical. A tower page could hang for good on "Loading tower status…".** A tower with a recent report
   and no old-style status row (every demo tower; a real tower whose reports carry no water inputs) crashed
   the page. Wi-Fi now reads "Unknown" there. `fix-demo-tower.png`
2. **Medium. The menu offered River map to owners and viewers, who then got "You do not have access".**
   It is now offered to River Sentry staff only, which is what the page allows.
3. **High. The public maintenance history accepted impossible dates**: an emptied date box saved year 0001,
   and years ahead were accepted. Both are refused by the API and the form. The default date is the
   visitor's today, and a tower with no records no longer shows a blank list.
4. **Medium. From date after To date said "No events match"**, which reads as "nothing happened". It now
   says the dates are the wrong way round.
5. **Medium (accessibility). Closing a confirm dialog lost the keyboard's place.** Focus returns to what
   opened it.
6. Low. A technician's account page said they had been given no access. It now names the role.
7. Low. A double click on Follow or on an access change could show "changed somewhere else". The second
   click is ignored.

Tests added: `MaintenanceDateTests` (API), `UiTestFixScreenTests` (fixes 1, 2, 4, 5). Fixes 6 and 7 have no
test of their own and were not re-checked by hand.

## Found, not fixed

Pages or functions other branches are changing (report only):

- **Medium.** During the flood the header count and the page's own count disagree (for example 340 and 231),
  because they refresh separately. Overview, Monitor and Towers also count "Armed" differently (River Guards
  in or out), with no words saying which. `flood-home.png`
- Low. "Stop flood" takes 10 to 12 seconds and shows the wording for loading or removing data.
- Speed: first loads of 4 to 7 s on tower, events and following pages; one area viewer's events page took
  18 s; Towers for an administrator is one page about 22,000 px tall.

Others:

- **Medium.** Two families or two areas may have the same name. Pickers (licensed client, grants) then show
  identical entries that cannot be told apart.
- **Medium.** Signed in with the API unreachable, the notification bell can be missing rather than marked
  unavailable (seen on a phone-width page; a desktop page showed the bell with "?"). Not pinned down.
- Low. A maintenance record entered with an old date replaces the tower's "last service" date (from the code).
- Low. Going back from a tower loses the search text on Towers (the state filter is kept).
- Low. A name of only spaces on Register tower says "Some of the values were not accepted" without naming it.
- Low. A follow list can show "NO LIST" next to "19 applied".
- Low. "There is no other tower to add" does not say that no tower has been chosen to warn other families.
- Low. `/remote` opens for any signed-in user (the command is still refused), and its tower picker is one long
  list with no search.

## Not tested

- Real sign-in, sign-up, password reset and a session ending (test identity cannot expire).
- Sending a remote command, approving a phone certificate, registering and revoking a tower key, webhooks and
  publishing a follow list by hand. The automated screen tests cover parts of these.
- River map editing; every edit dialog field by field.
- The released phone app on a phone (`ReleasedShellTests` covers what it loads). Fix 5's script is also on
  pages the app loads; it only acts when a dialog has closed and nothing has focus.
- Screen readers, zoom beyond the 320 px width, other browsers than Edge, signed-in pages on the dev site.

## Automated tests after the fixes

Run one project at a time: Domain 12, Application 70, Api 45, Mobile 70, Api integration 362, all pass.
End-to-end: 246 of 247 in the full run. The one failure (`DemoScreenTests`, demo data not loaded within 180 s
while the machine was busy) passed when run alone, in 3 min 18 s.
