---
id: remote-records
title: Remote commands and what their words mean
kind: task
routes: /remote, /device/{id}
roles: manager
words: disable silence alarm off enable command
---
River Sentry can ask a tower to turn its alarm off, to be disabled, or to be enabled again. Only River Sentry's named owner can send a command. Family administrators and owners can read what was done to their towers.

- **Queued**: waiting to be given to the tower.
- **On a phone**: a phone is carrying it.
- **Delivered**: handed to the tower. That is not the same as applied.
- **Applied**: the tower's own signed answer says so. Only this is done.
- **Refused**, **Expired** or **Cancelled**: it was not carried out as asked. After a cancel, check the tower's answer.

Remote commands have not yet been tried on a real tower.
