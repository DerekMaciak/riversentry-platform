# Warnings from other families: follow lists

Which towers of other families a family follows. Every tower of a following family sounds when **any one**
followed tower is actually wet. There is no daisy chain: a tower sounding because of another tower, or in a
drill, never sets off another family. Towers in between only pass the warning on.

**Status:** platform and controller are built. No firmware implements the tower side of the platform delivery yet
(the wire contract is `docs/follow-list-contract.md` in the firmware repository), so a list saved here stays
"Waiting". Nothing has run against a real tower.

## Who

| | May do |
|---|---|
| River Sentry administrator or technician | Change a list (with the second sign-in step), decide between lists, use the controller picker |
| Family administrator or owner | Read their family's list |
| Anyone else | Nothing |

## The master list and the towers

The platform holds each family's list and signs it, one header per tower, with the remote-command signing key
under its own tag (`RSFLIST1`). "Stop all signing" stops it too. A tower is given its list by the routes remote
commands use: its own poll every 30 s, forwarding through a family tower with internet, or a technician's phone.

| Screen says | Means |
|---|---|
| Waiting | No signed report from the tower matches the list yet |
| On a phone | A technician's phone has it; "given to the tower" is still not confirmation |
| Applied | The tower's own signed report matches the platform's list |
| Needs a decision | Changed on site, and different from the platform |
| Refused | The tower said why it did not take it |

A tower that has never sent a follow report is sent nothing over the internet, so older firmware is unaffected.

## Changes on site

A technician can change a list over Bluetooth in the controller. It applies at once, with no platform approval
or internet. The phone reports it later, and the tower's own signed report says the same. Until a person decides,
the platform sends nothing that would replace it. The choices are: use the platform's list, use one tower's list,
or keep every followed tower from both. Adopting a tower's list is refused if it follows a tower the platform
does not know, so nothing is dropped unseen.

## Which towers can be followed

A registered tower with an active identity key, outside the following family. A type with no water sensor
(RG-1A, CT-1A, CT-1B) cannot be picked. A type whose sensor is not yet known (CS-1A) can, flagged as
unconfirmed. A followed tower that stops qualifying (no longer listed, key revoked or replaced, disabled, moved
into the family) stays on the list and shows **Needs attention**.

## Paths

Each followed tower shows Path confirmed (date), Not yet confirmed, No answer or Needs attention. "Confirmed"
comes only from a follower's signed report that it verified a signed message from that source. The path test a
follower starts is specified for firmware and does not exist yet.

## Screens

The web page (also the platform app) has the rule banner, map and list side by side (stacked on a phone), pins that
follow and unfollow, each followed tower's path status apart from the delivery counts per tower, and a review step
that names every followed tower and what will not set the family off. While a family is sounding for a followed
tower, its alarm card says which tower, since when, and which of its own towers have and have not said they are
sounding (`IncidentDto.followed`, absent for the public).

## Trigger towers

A trigger tower is one some other family follows, by the platform's list or by what a tower says it holds. There is
no switch for it. Family and tower pages, lists and maps mark it with ▲ and words. `/triggers` shows arrows from
trigger tower to family and a "needs a look" list (faulty, silent, disarmed, never heard, or replaced). "Last did so"
counts real water only. Family members see this for their own towers; staff for all; the public for none.

`/river-map` (staff) has "What if this gets wet?" (configuration only, with each path's status) and editing by
choosing a tower and then a family, published one family at a time after a plain-language draft. Everything works
from the lists by keyboard; the map is a shortcut. Drag and drop is not built.

## Device pictures

`ProductType.ImageRef` replaces a picture. Bundled: RS-1B (the controller's `device.png`) and RG-1A (provisional,
editable source in `docs/ux/device-images/riverguard-rg1a.svg`). Other types say "Picture coming". The label plates
in `docs/ux/device-types` are not device pictures.

## API

`/api/v1/families/{id}/follow-list` (GET, PUT), `.../follow-list/resolve`, `/api/v1/follow-lists/directory`,
`.../field-report`, `/api/v1/follow-lists/triggers`, `.../carry/collect`, `.../carry/report`. Tower reports and frames ride
`POST /api/v1/tower-commands`. Test vectors: `docs/test-vectors/follow-list-v1.json`.

The store mobile app's routes are unchanged.
