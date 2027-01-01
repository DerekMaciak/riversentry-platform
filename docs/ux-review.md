# UX review of the website, 2027-01-01

Report only: no application code was changed. Branch `claude/ux-review`, from `dev` at 63d2d97. The
website and API ran on one PC (Testing sign-in, a throwaway database, demo data, calm and with the demo
flood playing), driven by Playwright in Edge. Roles: signed out, signed in with no access, viewer, family
administrator, owner, area viewer, River Sentry technician, River Sentry administrator. Desktop 1440×900
and phone 390×844, dark and light (all four for signed out and administrator; desktop dark and phone light
for the others). Screenshots are outside the repository, in the reviewer's scratch folder
`uxreview\shots\`.

Requests to outside hosts were blocked, so **maps have no background tiles** in the screenshots. Blank map
backgrounds are not reported as faults.

No compliance with any standard is claimed. "Being changed" marks work already under way on another
branch (Overview, Monitor and River map redesign, narrower rail, page header bar, spinner, sticky footer,
full-height tables, speed).

## Verdict

The honesty rules in the wording are better than usual: errors say they do not mean "no alarm", states use
a word and an icon, drills and the simulation summary look unlike real alarms. The weak part is the alarm picture
itself. During a flood the site says the alarm three times, gives different counts for it, does not say
where it is or what to do, and on the Alarms page puts sound-test buttons above the alarms. Fix that before
polishing anything else.

## Scorecard

Scale: **Good** (minor issues), **Fair** (works, with real problems), **Poor** (a user can be misled or
blocked).

| Standard | Score | Main reason |
|---|---|---|
| Nielsen 1, visibility of system status | Fair | Age of data is shown; counts disagree; some pages sit on "Loading…" |
| Nielsen 2, match with the real world | Fair | Incident codes, "a model that does not report", "CHECK", "×", "set off" |
| Nielsen 3, user control and freedom | Good | Cancel, Escape, links back |
| Nielsen 4, consistency and standards | Poor | Alarm/alert, four names for dashboards, two navigation systems, differing totals |
| Nielsen 5, error prevention | Fair | Flat lists of 700 towers; latitude and longitude start at 0 |
| Nielsen 6, recognition rather than recall | Fair | No tower search from anywhere; unexplained map symbols |
| Nielsen 7, flexibility and efficiency | Fair | Ctrl+K finds pages only; pages up to 37,000 px tall |
| Nielsen 8, minimalist design | Poor | Repeated banners, 21 green "OK" rows, long explanatory paragraphs |
| Nielsen 9, recover from errors | Good | Plain failure message with "Try again"; form errors rely on browser bubbles |
| Nielsen 10, help and documentation | Poor | No context help; terms such as River Guard and trigger tower are explained only here and there |
| WCAG 2.2 AA, perceivable | Fair | Repo's axe run passes; 11 px text; non-text contrast not measured |
| WCAG 2.2 AA, operable | Fair | Every page has the same title (fails 2.4.2); focus can sit under the sticky header |
| WCAG 2.2 AA, understandable | Fair | Inconsistent names; errors not tied to fields in our own words |
| WCAG 2.2 AA, robust | Fair | Several `role="alert"` blocks for one alarm; no screen reader test |
| ISA-18.2 alarm management | Poor | One banner per incident with no limit; no priority or grouping above family |
| ISA-101 HMI display | Fair | Colour is reserved and paired with shape; overview is buried under banners and normal values |
| Emergency warning messages (source, hazard, place, action, time) | Poor | No protective action and often no place or time |
| Web conventions: navigation | Fair | Rail plus module list plus admin tabs |
| Web conventions: page headers | Fair | Headings are clear; actions wrap oddly on phone (being changed) |
| Web conventions: tables and lists | Fair | Data grids good; card lists are not paged |
| Web conventions: forms | Fair | Labels are visible; required fields not marked |
| Web conventions: empty, loading, error | Fair | Error states good; some empty states wrong or contradictory |
| Plain language | Fair | Short sentences, but dense blocks and system words |

## Findings, ranked

Effort: **S** under half a day, **M** one to three days, **L** more.

### Critical

| # | Screen | What a user experiences | Standard broken | Fix | Effort |
|---|---|---|---|---|---|
| C1 | Overview, Monitor, Towers, header | During one flood: the header and banner say 350 towers, the red tile says 305, the sentence says "350 of 769"; later 624 and 564. Calm, Overview says 702 Armed and Monitor 750. Monitor shows Fault 0 while Towers shows Fault (11). River Guards are in some totals and not others. Nobody can say how big the emergency is. | Nielsen 1 and 4; ISA-101 | One counting service with one written definition used by every screen; show River Guards as a named part of the same total; count faults even when the tower is also in alarm | M |
| C2 | Overview, Monitor, Alarms (real alarms; from the code, `AlarmBanners.razor`) | A real flood draws one full banner per incident or family, with no limit. Twenty families means twenty stacked banners, each announced as an alert, with the page below them. The demo merges into one banner, so **the demo does not show this**. | ISA-18.2 (alarm flood); Nielsen 8; WCAG 4.1.3 | One summary ("20 families in alarm, started 2:09"), the three most relevant, "and 17 more" opening the list; group by river reach | M |
| C3 | All alarm banners and the header strip | "Flood alarm, 5 towers" and a family name. No river or place, no protective action, and the demo banner has no start time. A visitor does not know whether to move. | Emergency warning guidance (CAP/WEA: source, hazard, location, action, time); Nielsen 2 | Fixed order: what, where (place, river), since when, what to do ("Move to higher ground now"), how many towers heard. The owner must approve the action wording | M |
| C4 | Alarms, all roles | Order is: simulation bar, banner, amber status box, **two large "Test alert sounds" buttons**, then the alarms. On a phone no alarm entry is on the first screen. "Flood Danger Alert" looks like something to press to raise or acknowledge an alarm. | ISA-18.2; Nielsen 8; web convention (primary content first) | Alarm list first; move sound tests to the bottom, closed, named "Play a sample sound" | S |
| C5 | Towers, Monitor, Overview, map (signed out most) | Towers that cannot report are green "Armed". A visitor sees 109 of 109 Armed, "No alarm reported", and "No tower here is … without a recent report", although none has ever reported. | Nielsen 1 and 2; ISA-101 (do not show unmeasured as normal); the repo's own "never imply armed from no data" rule | This is a recorded owner decision (`requirements.md`: RS-1A is armed and is shown so). Keep "Armed" but draw it differently: grey outline, "Armed · not monitored", its own count and map shape; remove the "without a recent report" sentence for them. **Owner decision** | S–M |

### High

| # | Screen | What a user experiences | Standard broken | Fix | Effort |
|---|---|---|---|---|---|
| H1 | Every page | The browser tab, history, bookmarks and a screen reader's first words are always "River Sentry Platform". The fixed `<title>` in `App.razor` comes before `HeadOutlet`, so each page's `PageTitle` is ignored. | WCAG 2.4.2 (level A) | Remove the fixed title or move it into a default `PageTitle`; add a test | S |
| H2 | Alarm pages in a flood | The alarm is said three times (header strip, yellow simulation bar, striped card). The page heading starts about 420 px down on desktop and 470 px on phone; at 1920×1080 "Large screen view" spends the top half on banners and tiles and shows three and a half towers. | Nielsen 8; ISA-101 | One alarm element per screen; fold the "SIMULATION" sentence into it; on the wall, one slim banner and no "See simulation" button | S |
| H3 | Tower page, Overview | Under an **Active** alarm: "No alarm events have been received by this site for this tower". Under hundreds of alarms, Overview "Recent alarms: No alarm events have been received". One of the two must be wrong in the reader's eyes. | Nielsen 1 and 4 | Feed history from incidents as well as alert events, or merge the two panels | S–M |
| H4 | Alarms, "What are these sounds?" | Says these are sounds "you may hear on your phone when a River Sentry device detects rising water". Notifications says no push messages are sent yet. A person may wait for a phone that will not ring. | Nielsen 2; truthful status | Say plainly that this website does not ring your phone; change only when push exists and is proven. Check the app shell wording too | S |
| H5 | Tower page, health | Heading "Self-test OK" with 21 green rows including "Speaker", "Red light", "White light"; the Sensors card above says Lights and Speaker "Not checked". Faults would be lost in the green. | Nielsen 4 and 8; ISA-101 (show exceptions) | Show failures and unchecked first, "18 checks passed" closed; one source for lights and speaker | S–M |
| H6 | Towers, Monitor, Alarms, Tower keys, Warnings from other families | Phone heights seen: Towers 30,785 px, Tower keys 36,499 px (no search), Monitor 37,051 px, Alarms 26,622 px; the follow page has about 490 controls. Controls and the footer are out of reach. | Nielsen 7 and 8; web convention | Page or virtualise; families closed by default with alarmed ones first; search on Tower keys. Partly being changed (full-height tables, speed) | M |
| H7 | Remote controls, River map, Maintenance, Following, Events | The tower or family picker is one native list of hundreds of names with no search. On Remote controls a wrong pick sends a command to the wrong tower. | Nielsen 5 and 6 | One shared search-as-you-type picker showing family, location and state; repeat them in the confirm step | M |
| H8 | Map, Overview, Monitor | Clusters are yellow squares with "×" and "3 CHECK". "×" reads as "closed" or "broken", "CHECK" does not say what to check. The key uses pill shapes that look like buttons and do not look like the markers. | Nielsen 2 and 6; ISA-101 | Use the same shapes in the key; replace "×" and "CHECK" with "3 faults/off" and a fault symbol; make the key plain. Being changed (map) | S |
| H9 | River map, Trigger towers, Warnings from other families | Letters, numbers and grey dots pile on each other; the meaning of A versus 1 is not beside the picture. Hundreds of overlapping "+" pins cannot be tapped on a phone. | Nielsen 6; WCAG 2.5.8 spacing | Cluster, label with family names, and make the list the primary control. River map being changed | M |
| H10 | Global search | "Search modules (Ctrl+K)" finds pages, not towers, families or places. The thing people look for most is a tower. | Web convention; Nielsen 7 | Search towers, families and places too, and rename it "Search" | M |
| H11 | Tower page, tower rows, tiles, map (demo flood) | A simulated alarm shows the same solid red "FLOOD ALARM" banner, red badge and red pins as a real one. Only the yellow bar above and a small "DEMO" or "SIMULATED" tag tell them apart, and they scroll away. A screenshot or a glance during a demonstration reads as real. | The repo's "real and drill never look alike"; ISA-101; emergency warning guidance | Use the striped "SIMULATION:" style everywhere a simulated alarm is drawn | S–M |
| H12 | Area page | A county or area viewer gets a plain list of family names: no alarm state, no counts, during a flood with 141 towers sounding in that area. | Nielsen 1; ISA-101 | State badge and "n of m in alarm" per family, alarmed first | S |

### Medium

| # | Screen | What a user experiences | Standard broken | Fix | Effort |
|---|---|---|---|---|---|
| M1 | Site-wide | "Alarms" page titled "Alerts" in code and saying "Checking for alerts"; "Flood alarm" and "Flood Danger Alert"; "Overview", "Monitor", "Central monitor", "Large screen view"; "Event history" and "Events"; "Unknown" and "Not known". | Nielsen 4; plain language | One word list in `Words`; "alarm" everywhere | S |
| M2 | Alarms, signed out | "Live alarm status is not available here yet." The visitor cannot tell whether the site is broken or never shows alarms. | Nielsen 1; plain language | "These public towers do not report to this website. Listen for the tower siren." | S |
| M3 | Alarms, tower page, audit | "Incident 3AB1160A-1798834188", "LoRa", "Permanent ID"; audit rows read "Updated · Tower" without saying which. | Nielsen 2 | Hide codes under "Details"; name the record in the audit row | S |
| M4 | Alarm cards and strips | Two or more `role="alert"` blocks repeat the same alarm, and their counts change every few seconds; a screen reader may re-announce them continually. To be confirmed with one. | WCAG 4.1.3; Nielsen 8 | One live region announcing new alarms only; counts outside it | S |
| M5 | Data tables, Areas, Users, Device types | The same pages have module navigation on the left and a second row of seven tabs; "Areas" under Towers shows administration tabs. | Nielsen 4; navigation convention | Drop the tabs or drop the duplicate modules | M |
| M6 | Register tower | Latitude and longitude start as 0, 0; no map to pick or check the place; required fields are not marked; errors are browser bubbles one at a time, and the focused field can end up partly under the sticky header and alarm strip. | Nielsen 5; form convention; WCAG 2.4.11, 3.3.1 | Empty coordinates, map picker, "(required)", messages under fields, `scroll-padding-top` | M |
| M7 | Monitor filters, Alarms "What are these sounds?" | A collapsed "Filters" card looks like an empty box; the disclosure has no chevron. | Nielsen 6 | Add the expand mark | S |
| M8 | Licensed clients and other grids | With no records at all: "No records match." and pager arrows over "0-0 of 0". | Empty-state convention | "No licensed clients yet", with the action; hide the pager | S |
| M9 | Tower page | "Delete simulated tower" sits beside "Issue a key" inside "Upload keys". In confirm dialogs the destructive button looks like Cancel. | Form convention; Nielsen 5 | Separate danger area at the end; a destructive button style | S |
| M10 | Overview | A five-sentence paragraph of counts sits above tiles that repeat most of them. | Plain language; Nielsen 8 | One sentence; the rest in the tiles. Being changed | S |
| M11 | Events, Users, Remote controls, Families, Areas | "Loading…" with nothing else for several seconds; Events adds "Nothing is known yet". | Nielsen 1 | Spinner and skeletons. Being changed | — |
| M12 | Alarm and event times | "2:10 PM" with no date; no age beside it in lists. During a long flood yesterday and today look alike. | Nielsen 1; emergency message guidance | Relative age plus date when not today | S |
| M13 | Technician | Overview says "No towers in your account yet. Ask a River Sentry administrator to give you access", and a demo tower listed on Tower keys opens as "Tower not found" from its own address. Correct by permission perhaps, but it reads as a broken account. | Nielsen 1 and 9 | Word the overview for a technician; from Tower keys, do not offer or explain what cannot be opened | S |
| M14 | Family administrator | The menu offers "Areas", which opens "0 · No areas yet." | Navigation convention | Hide it when there are none | S |

### Low

| # | Screen | Finding | Fix | Effort |
|---|---|---|---|---|
| L1 | All | No "Skip to content" link; landmarks exist, but a keyboard user passes rail, filter and module list. | Add the link | S |
| L2 | Rail, badges, map | Up to about a dozen 11 px text items on a page. | 12 px floor, 14 px for anything that matters. Rail being changed | S |
| L3 | Desktop and follow map | No target under 24 px was found, but 5–11 per desktop page are under the project's 48 px rule (44 px used as the test), and several hundred on the follow map. | Enlarge the small ones | S |
| L4 | Data grids | "Edit" is outlined, "History" and "Open" are bare text. | One style | S |

## By role

| Role | Notes |
|---|---|
| Signed out | The weakest experience for the most people: C5, M2, H4, no protective guidance. Demo towers are correctly hidden ("Tower not found"). |
| No access | Account says plainly that no access was given. It should also say what to do next and whom to ask. |
| Viewer, owner, family administrator | A small family view is much clearer than the administrator's. Alarms still leads with sound tests (C4). |
| Area viewer | The area page says nothing about state (H12); Towers is about 14,000 px. |
| Technician | Tower keys is a very long list with no search (H6); confusing dead ends (M13). |
| River Sentry administrator | Carries most of C1, H6, H7, M5. |

## Top 10, in order

1. One definition of every count, used everywhere (C1). M
2. A bounded, grouped alarm summary before any real multi-family event (C2, H2). M
3. Alarm message with place, time and what to do; owner approves the words (C3). M
4. Alarms page: alarms first, sound samples last (C4). S
5. Remove the phone-alert sentence that promises what does not exist (H4). S
6. Stop drawing unmonitored towers and simulated alarms like the real thing: owner decides on C5; H11. M
7. Fix the page titles (H1). S
8. Remove the "no alarm events" contradictions and the self-test contradiction (H3, H5). S–M
9. Searchable tower picker, first on Remote controls (H7). M
10. Page the long lists and search them (H6). M

Quick wins of a few hours each: 4, 5, 7, M2, M7, M8.

## Done well, keep

- Failure states: "This does not mean there are no alarms", with "Try again", checked with the API unreachable.
- "No alarm reported", never "all clear"; unknown is its own state.
- State shown by word, icon and shape; drill banners and the simulation summary are clearly unlike a real alarm
  (but see H11).
- Confirm dialogs name the person and the role and start on Cancel.
- No sideways scrolling at phone width; no target under 24 px found; visible focus outline on the controls tabbed.

## Suggested next steps beyond fixes

- **Context help**: a "?" in each page header opening a short panel for that page, written in Markdown in
  the repository, plus one glossary (tower, family, River Guard, trigger tower, armed, unknown). Cheap and
  reviewable. **M**
- **A chat assistant** should wait. A wrong or out-of-date answer about whether a place is in alarm is a
  life-safety risk. If built later, limit it to "how do I" questions over the help text, and have it link
  to the live page for any state rather than say it.

## Not judged

- **Screen readers** (NVDA, VoiceOver, TalkBack): not run. M4 and the alarm announcements need it.
- **Real users**: nobody was watched using it. Whether people understand "Armed", "Unknown" or the map
  symbols under stress is unproven; a five-person test with a timed "is my place in danger, what do you do"
  task is the most useful next check.
- **A real phone**: phone results are an emulated viewport. Sunlight, wet hands, sound, the store app and
  its shell were not tried.
- **A real alarm**: only the simulation was played. C2 and the real banner wording are from the code.
- Map tiles, colour contrast (relied on the repo's axe tests, not re-run), 200% zoom, text spacing,
  reduced motion, a full keyboard walk-through, real sign-in, sending a remote command, and most dialogs
  that open after an action.
