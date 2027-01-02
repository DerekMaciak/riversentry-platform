---
id: disabled-disarmed
title: What Disabled and Disarmed mean
kind: task
routes: /, /towers, /devices, /device/{id}, /monitor
roles: everyone
words: turned off not protected armed fault owner disable shut off silence
---
## Disarmed
The tower reported that it is disarmed: it is **not watching for water** and does not sound, also not for other towers' alarms. It is not armed or disarmed from this website.

## Disabled by the family owner
A family owner can turn a tower off for a time with the controller app and the owner code. **This website shows that as Disarmed, not Disabled.** It does not show who did it or how long is left.

- With the timed disable, the tower turns itself back on after the chosen time: 24 hours unless another time is chosen, at most 72. If its sensor is then wet, it sounds.
- The timed disable is new and is not yet in every tower or app version. A tower without it stays disarmed until someone arms it again.

## A water alarm the owner shut off
The owner can also shut off a water alarm for a short time. This is new too. **This website has no label for it:** the tower can show Armed while its sensor is still wet. It sounds again if it is still wet after the set time, normally 5 minutes.

## Disabled
On this website, Disabled means only that River Sentry turned the tower off from a distance, and the tower confirmed it. It is **not protecting**: its own water sensor raises no alarm and nobody is warned by it.

- A timed disable ends after at most 72 hours. The tower still sounds other towers' alarms.
- A permanent disable lasts until River Sentry enables it again. The tower also stays silent for other towers' alarms.

After a timed disable ends, the tower shows Unknown until it reports again.

## Fault
A fault means the tower reported a problem with a part of itself. It is separate from its state.
