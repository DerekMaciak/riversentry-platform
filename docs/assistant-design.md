# Help and assistant: design

Status: built on branch `claude/help`, for development only. **No real model has answered a question yet**:
every test and local run uses a stand-in that is not an AI. Nothing is deployed and no Azure resource or
role was created by this work.

## Parts

| Part | Where | What it does |
|---|---|---|
| Help topics | `src/RiverSentry.Help/Topics/*.md` | One short file per page and task. Front matter: `id`, `title`, `kind` (page or task), `routes`, `roles`, `words` |
| Help service | `RiverSentry.Help`, `GET /api/v1/help?q=&route=`, `GET /api/v1/help/{id}` | Topics filtered by the caller's role on the server. The website uses the library in-process (so anonymous visitors do not share the API's anonymous rate limit); everything else uses the API |
| Assistant service | `src/RiverSentry.Assistant` | Its own host. Model, tools, pending actions, conversation log |
| Website | `HelpButtons`, `HelpPanel`, `AskPanel`, `/help` | Renders only. No agent code, model setting or key. Knows one setting, `Assistant:Url` |

The site works fully without the assistant: with no `Assistant:Url`, or the service down or unconfigured,
the Ask panel says it is not available and nothing else changes.

## Identity: never more rights than the user

The client sends the user's own platform access token to the assistant. The assistant holds **no credential
for the platform** and no connection to its database. It calls the platform API with that token, so every
permission, MFA, named-owner, rate and audit rule applies unchanged. It learns who is asking from
`GET /api/v1/me`, which is also what validates the token.

This forwards a token issued for the API through a second service. The stricter arrangement is the OAuth
on-behalf-of flow (its own app registration and audience, exchanged for an API token). It needs an Entra
app registration that does not exist yet: **owner decision before production**.

## HTTP contract, version 1

All but `status` need the user's token. DTOs: `RiverSentry.Contracts/DTOs/AssistantDtos.cs`.

| Request | Answer |
|---|---|
| `GET /v1/status` | `{available, standIn, retentionDays}` |
| `POST /v1/messages` `{message, history}` | `text/event-stream`; each `data:` is `{type, text?, source?, action?}` with type `delta`, `replace`, `source`, `action`, `error`, `done` |
| `GET /v1/actions/{id}` | the card |
| `POST /v1/actions/{id}/confirm` `{typed}` | the card with its outcome |
| `POST /v1/actions/{id}/cancel` | the card |
| `DELETE /v1/history` | removes the caller's conversations and cards |

A stream without `done` was cut off. Text arrives a sentence at a time, each checked first.

## Changes

The model cannot change anything. A change tool creates a **pending action** from ids and values only; the
service reads the targets as the user and writes the card itself (names, old and new values, warnings). It
is bound to the user, expires in 5 minutes and can be used once. Confirm reads the targets again; if
anything differs, or the permission went, nothing is done. Then the platform endpoint runs with its normal
checks, and the card reports what the platform answered. "Sent" is not "applied". Remote commands need the
tower or family name typed, as the website does, and list every tower. A permanent disable is still signed
with the security key on the Remote page. The platform's audit log records the request as the user's, with
"via assistant" (a label only; it grants nothing).

## Inventory of actions

`ActionInventory.cs` lists every changing request of the API with its tool, or why it has none; a test fails
when a new one is not listed.

Covered: edit a tower's name, description, notes or visibility; follow and stop following; mark
notifications read; add and delete a maintenance record; edit a family's details; add or remove a family in
an area; give and remove access; remote alarm off, disable, permanent, enable; cancel a command; stop or
allow signing; acknowledge a notice.

Not covered yet: create families, areas, towers and device types; the admin data tables; follow lists;
tower key revocation; phone certificate approval; River Sentry administrator and technician roles; single
notification read. Deliberately not: anything that answers with a secret (keys, webhooks), account
deletion, and device or phone protocol requests.

## Safety

- A question about danger gets fixed guidance and never reaches a model. The match is by words, so it will
  miss some phrasings.
- A sentence claiming someone or somewhere is safe replaces the whole answer with that guidance. Also by
  words: a filter, not a guarantee. The instructions to the model say the same.
- Sources and measured times are listed by the service from what its tools read, not by the model.
- Tool data is marked as data; contact details and secrets are removed before a model sees it. Names and
  notes can still carry instructions: the protection is that the worst outcome is a card the user declines.

## Storage and limits

SQLite file of the service's own (`Assistant:DatabasePath`; on App Service `%HOME%/data/assistant.db`).
Questions, answers, tool names and cards are kept `Assistant:RetentionDays` (30), removed when next used,
and at once by `DELETE /v1/history` (the website calls it before deleting an account; if the service is
down then, they age out). Limits: 6 questions a minute and 100 a day per user. One instance only: a second
instance would need a shared store.

## Trying it on one machine

Run the API, then `dotnet run --project src/RiverSentry.Assistant` (port 5230, the stand-in that is not an AI), and start the website with `Assistant__Url=http://localhost:5230`.

## Switching it on in development

The owner has created Azure AI Services account `riversentry-ai-dev` (`rg-riversentry-dev`) with deployment
`chat` (gpt-5.4-mini 2026-03-17, DataZoneStandard, capacity 30). Nothing uses it yet.

1. Create a Linux web app `riversentry-assistant-dev` on the existing development plan, .NET 10, HTTPS only,
   with a system-assigned managed identity.
2. Give that identity the role **Cognitive Services OpenAI User** on `riversentry-ai-dev` only:

       az role assignment create --assignee-object-id <identity principal id> --assignee-principal-type ServicePrincipal \
         --role "Cognitive Services OpenAI User" \
         --scope $(az cognitiveservices account show -g rg-riversentry-dev -n riversentry-ai-dev --query id -o tsv)

3. Run the workflow **Deploy assistant to development** (`deploy-assistant-dev.yml`): it publishes the
   service and sets its settings (`Assistant__PlatformUrl`, `__Provider=AzureOpenAI`, `__Endpoint`,
   `__Deployment=chat`).
4. Set `Assistant__Url=https://riversentry-assistant-dev.azurewebsites.net` on `riversentry-web-dev`.

To be checked at first use: that the account's `cognitiveservices.azure.com` endpoint accepts the
`/openai/v1/` path with a token for `https://ai.azure.com/.default`. `Assistant:Provider` may instead be
`AnthropicFoundry` (`Endpoint` = the Foundry resource name), also by managed identity; never tried.

## Later

Phone apps use the same contract. Before production: on-behalf-of tokens, a shared store if more than one
instance, a review of what is logged, and evaluation of a real model against the safety cases.
