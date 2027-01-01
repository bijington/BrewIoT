# Operator API v1

Web and MAUI use the same OperatorClient. Open Recipes or Devices over HTTPS and enter the API token. Razor keeps credentials in a server-side memory session and uses an HTTPS-only session cookie. For standalone hosting set `services__apiservice__https__0` to the HTTPS API address. MAUI accepts an HTTPS address and keeps the token in memory until disconnect. Full workflows follow in M5.

## Access

Provide distinct randomly generated bearer tokens through protected configuration under `Authentication__ReaderToken` and `Authentication__OperatorToken`. Generate at least 32 random bytes per role and encode as hex. Missing credentials or configured tokens shorter than 32 characters grant no access. Send the appropriate token in the Authorization header using the Bearer scheme. Use HTTPS. Plain HTTP is accepted only on loopback for development. Never proxy untrusted traffic to this development setup, or embed credentials in the browser or source. Rotate by replacing secrets and restarting the API.

The role tokens are a local interim mechanism. They do not identify individual users.

## Routes under /api/v1

Both roles can read. Writes require Operator. Lists take offset (default 0), limit (1–100, default 25) and includeArchived (default false). DTOs use lower camel case and UTC timestamps. See [shared DTOs](../shared/BrewIoT.Shared.Models/V1/) and [HTTP examples](../scripts/operator_smoke.py).

| Method and path | Behavior |
|---|---|
| GET /recipes | Latest revision per recipe |
| POST /recipes | Create a draft from RecipeContent with optional full formulation and profile. Supply UUIDs for linked children. |
| GET /recipes/{recipeId}/versions | Revision history |
| GET /versions/{id} | Full version, content and concurrencyToken |
| PUT /versions/{id}/metadata | Replace name, description and notes of a draft |
| PUT /versions/{id}/profile | Replace a profile or remove with null. Retain existing profile and referenced step IDs. |
| POST /versions/{id}/publish | Freeze the draft |
| POST /versions/{id}/duplicate | Copy to a separate draft recipe with remapped child IDs |
| POST /versions/{id}/draft | Start a new draft from the latest published revision |
| POST /versions/{id}/archive | Archive the parent using its latest revision |
| GET, POST /batches | Filter by recipeVersionId or create against a published version |
| GET, PUT, DELETE /batches/{id} | Read, edit basic metadata or archive |
| GET, POST /devices | List or register a controller with unconfirmed Pause policy |
| GET, PUT, DELETE /devices/{id} | Read, rename or archive |
| GET, PUT /devices/{id}/policy | Latest request and last acknowledged revision, or request a new revision. Applied state requires a fresh controller report. |
| POST /jobs | Reject invalid requests and block starts pending verified device state in BIOT-020. Never queues commands. |

Supply the current concurrencyToken on recipe and policy mutations. Batch and device edits take version, including zero for a new record. DELETE takes version in the query string. Refresh on 409. Bad JSON returns 400, missing credentials 401, insufficient role 403, missing reads 404 and invalid values 422. Publication alone never makes a batch executable.

## Verification

Build BrewIoT.Server.slnf, run both test projects and follow [database smoke instructions](DATABASE.md) on temporary SQLite and disposable PostgreSQL. Run `python3 scripts/smoke-web.py` for authenticated Razor forms over HTTPS. Smoke tests use ephemeral role tokens. They verify access control, draft preservation, remapped links, stale and archived edits, policy intent and blocked job requests.

See [monitoring](MONITORING.md#read-contract) for the v1 snapshot, history and SignalR contracts.
