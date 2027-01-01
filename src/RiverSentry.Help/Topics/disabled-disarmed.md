---
id: disabled-disarmed
title: What Disabled and Disarmed mean
kind: task
routes: /, /towers, /devices, /device/{id}, /monitor
roles: everyone
words: turned off not protected armed fault
---
## Disarmed
The tower reported that it is disarmed: it is **not watching for water**. It is not armed or disarmed from this website.

## Disabled
River Sentry turned the tower off from a distance, and the tower confirmed it. It is **not protecting**: its own water sensor raises no alarm and nobody is warned by it.

- A timed disable ends after at most 72 hours. The tower still sounds other towers' alarms.
- A permanent disable lasts until River Sentry enables it again. The tower also stays silent for other towers' alarms.

After a timed disable ends, the tower shows Unknown until it reports again.

## Fault
A fault means the tower reported a problem with a part of itself. It is separate from its state.
