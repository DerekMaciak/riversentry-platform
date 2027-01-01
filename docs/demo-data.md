# Demo data

Made-up towers for showing the platform to people, in the development database only.

## Switching it on

It is off unless the API has the setting `Demo:Enabled` = `true` (app setting `Demo__Enabled`), and even then
only on a development system: an App Service whose name ends in `-dev`, or, away from Azure, the Development
or Testing environment. A copied setting does nothing on the production apps. Where it is off, every demo
request is refused with 403 and nothing is written.

## The buttons

On **Data tables** (`/admin`), for River Sentry administrators.

- **Load demo data** adds what is missing and puts the demo back to calm. Trigger links people set are kept.
- **Play flood** moves a flood from the head creeks down the river in 24 steps, about two minutes. It can be
  played again. **Stop flood** returns to calm; a flood left on ends by itself after 30 minutes.
- **Remove demo data** deletes the demo towers, families, areas, alarms and trigger links. The audit log and
  the table history keep the record that they were there.

### While a button works

Writing 660 towers can take longer than a request may (the website waits 30 seconds, Azure about four minutes),
especially on a small database. So the API runs each button's work on its own, one at a time. It answers 204 if
the work is over within five seconds, and otherwise 202 with the job; `GET /api/v1/admin/demo` says how it ends.
The card says "Still loading demo data" (or removing), with the stage and the seconds, and says it is done only
when the API has said so. Pressing again while it runs joins the same job, and nothing else can be started on
top of it. Leaving the page does not stop it. The job is held in memory: if the API restarts, the card says it is
not known whether the work finished, and the counts show what is held. Each load or removal is one transaction.

## What is in it

600 towers in 20 families of 5 to 180 along the Guadalupe downstream of Comfort and the creeks that join it,
and 60 River Guards in 12 of them. The river is real; every site and name is invented. Every demo row has an id beginning
`de300000-`, a name beginning "Demo", and the towers are marked simulated and private.

Load only adds what is missing: it never moves a demo tower or renames a demo family or area already loaded.
After the plan changes, use **Remove demo data** and then **Load demo data**. Remove also deletes trigger links
people set on demo families.

## Rules it keeps

- Nothing demo is in any anonymous answer (`GET /api/devices` is unchanged) or in the licensed API.
- No webhook, licensed event, push or e-mail. The signed-in inbox may list demo alarms, faults and state changes, every one titled SIMULATION.
- Demo and real towers cannot be moved into each other's families, follow each other, or be sent commands.
- A real alarm is shown before the simulation everywhere.
- The flood follows the trigger links set in the pages: only chosen towers, only when wet, not passed on.
- The demo counts a saved trigger list as held by the towers at once, and says so on screen.
- River Guards are planned: their software does not exist yet. They are never on a map and never a source.
