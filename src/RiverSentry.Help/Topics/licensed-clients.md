---
id: licensed-clients
title: Licensed clients
kind: page
routes: /admin/api-clients, /api-clients, /api-clients/{id}
roles: admin
words: api key webhook integration
---
Customers who may read tower data through the licensed API. A client covers chosen areas and families, and sees only public towers.

- A key is shown only once. Give it over a private channel.
- A webhook sends each new alarm event to an https address, signed. Its signing secret is shown once.
- Revoking a client stops its keys and webhooks at once and cannot be undone.

The licensed feed is not a sole warning system.
