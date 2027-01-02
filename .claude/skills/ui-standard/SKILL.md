---
name: ui-standard
description: RiverSentry's design system and UI rules. Use for ANY user-interface work - adding or changing a page, component, dialog, form, table, style, colour, icon, navigation, alarm display or on-screen wording in the website (Blazor) or an app (.NET MAUI), and when asked to make something look better or consistent. Requires shared controls and forbids duplicated UI code.
---

# RiverSentry UI standard

Calm, modern and plain: a person at a river at night, or an owner checking before bed, must read the
state at once and never be told more than we know.

## Before writing any UI

1. **No duplicated UI code.** Look in [shared controls](references/shared-controls.md) first. Reuse
   it, or extend it with a parameter. Markup, CSS or code-behind needed twice becomes a shared control
   in the same change. No inline `style`, no new hex colour, no page-local copy of a list, badge,
   banner, dialog or word list.
2. Follow the [visual standard](references/visual-standard.md): brand colours, type, spacing, radius,
   elevation, motion and every component. Dark and light, both.
3. Follow the accessibility skill, `.claude/skills/accessibility/SKILL.md` (WCAG 2.2 AA; not repeated here).
4. **Do not change what the released store app shows.** It loads the production website with
   `?shell=mobile` and no `appv`, and renders `RiverSentry.UI.Shared` components. New looks go in
   `RiverSentry.Web/wwwroot/look.css` under `:root[data-look]`; `ReleasedShellTests` fails if one reaches
   the store shell, which keeps today's (tokens included: its CSS is the shared file). Read
   `docs/mobile-app-compatibility.md` and `docs/platform-app.md`.

5. **A changed screen updates its help.** Change the topic in `src/RiverSentry.Help/Topics` in the same
   change: what the screen says and what help says must agree. A new page needs a topic listing its route
   (`HelpTests` fails without one). Help says only what the code does, and names what is not yet built.
   A change a person can make from a screen also goes in `ActionInventory` (the assistant's list).

## Page layouts

| Kind | Order |
|---|---|
| All | `PageFrame`; `PageHeader` (the one `h1`, count badge, at most one primary action); content; no footer actions on lists |
| List | search and filter chips, result count, rows or cards, pager; empty state |
| Detail | identity and state badge, alarm banner if any, tabs or cards of facts (`.kv`), actions; destructive ones last, apart |
| Form | sections in cards, one column, `.actions` at the end, result in `ActionNote`, unsaved values kept on failure |
| Dashboard | alarms first, then counts that open the matching filtered list, then cards in a grid |
| Monitor / wall | alarms first and never filtered away; tiles, list, "last updated" always visible |

## States: every data view handles all five

| State | Show |
|---|---|
| Loading | "Loading…" or skeleton. No counts, no state words |
| Empty | What is not here and what to do. Empty is not "safe" |
| Error | What failed, "Try again", and that it does **not** mean there are no alarms |
| Stale | "Not updating" and the time of the last good read; keep old values, marked old |
| Partial / unknown | "State not known", with how many were heard of how many |

## Wording

- Plain English, short sentences, sentence case. Say "water sensor", not product jargon.
- **Never imply safe, armed, clear or done from partial, old or cached data.** Say "No alarm reported"
  with how many towers were heard, not "All clear". Nothing is done until the tower says so.
- Every reading carries its age. A value not measured is "Not measured" or "Not recorded", never 0 or OK.
- Buttons say the act ("Revoke key"), not "OK" or "Yes". "Cancel" leaves without doing it.
- One wording per thing: use the shared word lists (`TowerStatus`, `Words`).

## Alarm presentation

- Order: real alarm, drill, disabled or fault, disarmed, unknown, well. Alarms sit above everything.
- Real: solid red, triangle icon, "FLOOD ALARM" (or "HIGH WATER ALARM" / "FLOOD WARNING" as reported).
  Drill: violet dashed stripes and "DRILL: not a real alarm". The two never look alike.
- Always word + icon + shape, never colour alone; name, family, cause, start time, who was not heard.
- An alarm never disappears because data went stale; say "Current state not known".
- Stopping an alarm needs one obvious control and reports per tower what answered.

## Responsive

From 1100px two or three columns with docked rail and pane; below 1100px one column; below 700px
drawer instead of rail, tables become cards. Targets 48px. No sideways page scroll at 320px; names of
32 characters wrap; rows wrap their badges below rather than squeeze the name; nothing fills a phone on its
side (390px high) so the page cannot be scrolled. Nothing needs hover or swipe. Text at 200% loses nothing.

**Rule: a screen change is not done until the responsive sweep passes and someone has looked at its
pictures.** How: [ui-testing](../ui-testing/SKILL.md).

## Review checklist

- [ ] Help topic for the screen still true (rule 5)
- [ ] Shared controls used; nothing copied; no new hex or inline style
- [ ] Responsive sweep passes and its pictures were looked at ([ui-testing](../ui-testing/SKILL.md)); a wall screen too
- [ ] Loading, empty, error, stale and unknown all tried
- [ ] Nothing says safe or done without a fresh answer; drill cannot be read as real
- [ ] Keyboard, focus and reduced motion checked (accessibility skill)
- [ ] Store shell (`?shell=mobile`, no `appv`) unchanged
- [ ] Screenshots before and after in the change description

Background and alarm-state rationale: `docs/ux/design.md`. Open duplications: `docs/ui-audit.md`.
