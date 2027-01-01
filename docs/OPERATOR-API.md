# Operator API v1

BIOT-010 starts from M2 commit `73ef59f`. Web and MAUI register the same `OperatorClient` in the .NET 11 target of BrewIoT.Shared.Models. See [web and MAUI sessions](CLIENT-SESSIONS.md) for credential storage, live monitoring and server address configuration.

## Access

Provide distinct randomly generated bearer tokens through protected configuration under `Authentication__ReaderToken` and `Authentication__OperatorToken`. Generate at least 32 random bytes per role and encode as hex. Missing credentials or configured tokens shorter than 32 characters grant no access. Send the appropriate token in the Authorization header using the Bearer scheme. Use HTTPS. Development harnesses explicitly enable loopback-only HTTP authentication. Never proxy untrusted traffic to this development setup, or embed credentials in the browser or source. Rotate by replacing secrets and restarting the API.

The role tokens are a local interim mechanism. They do not identify individual users.

## Routes under /api/v1

Both roles can read. Writes require Operator. Lists take offset (default 0), limit (1–100, default 25) and includeArchived (default false). DTOs use lower camel case and UTC timestamps. See [shared DTOs](../shared/BrewIoT.Shared.Models/V1/) and [HTTP examples](../scripts/operator_smoke.py).

| Method and path | Behavior |
|---|---|
| GET /session | Verify the token and read canOperate |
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
| GET, POST /devices | List or register a controller with unconfirmed Pause policy. The nullable capabilities field contains the last validated platform, firmware, heat/cool flags and temperature bounds. |
| GET, PUT, DELETE /devices/{id} | Read, rename or archive |
| GET, PUT /devices/{id}/policy | Latest request and last acknowledged revision, or request a new revision. The nullable commandStatus describes delivery of the latest request. Compare lastAcknowledgedRevision with the fresh snapshot report policyRevision. Offline reports are unknown. Protocol 1 is required for changes. |
| POST /jobs/preflight?expectedPolicy=N | Check the selected device and batch against fresh state, leases, policy and capabilities. Returns 204 without saving a job or command. |
| POST /jobs | Submit deviceId and batchId. Returns 202, a job DTO and its Location. |
| GET /jobs/{id} | Read requested and reported state, ordered stages, latest command decision and UTC timestamps. |
| POST /jobs/{id}/pause or /resume | Request a transition for the live running or paused job. |
| POST /jobs/{id}/cancel | Cancel an unsent start or request cancellation of a possibly dispatched job. |
| POST /jobs/{id}/reset-fault | Acknowledge this specific faulted job and request local recovery checks. |

See [policy delivery and timeout limits](DEVICE-MQTT.md#offline-behaviour--biot-019) for interpreting pending, acknowledged and installed revisions.

The operator clients pass the reviewed revision as `expectedPolicy` on POST /jobs. The API compares it under the device lock. A change returns 409. The body still contains only deviceId and batchId.

Supply the current concurrencyToken on recipe and policy mutations. Batch and device edits take version, including zero for a new record. DELETE takes version in the query string. Refresh on 409. Bad JSON returns 400, missing credentials 401, insufficient role 403, missing reads 404 and invalid values 422. Publication alone never makes a batch executable.

## Job execution · BIOT-020

Starting checkout `73c84e5` on M4. Use the shared OperatorClient with a published version, open batch and configured simulator. POST the start only after operator confirmation. The API checks the current broker session and state, device identity, protocol, acknowledged and installed policy, actuator capabilities and every stage target. The controller independently enforces its own limits. A completed or cancelled job ID may still appear on an available controller. A faulted controller requires recovery.

Control POSTs take no body and return 202. Follow Location or call JobAsync. A queued request can still be rejected or expire. Use latestCommand for delivery and acceptedUtc for start confirmation. Use reportedState for physical progress and the live device snapshot for freshness and stagePhase. Job stage timestamps and hold counts represent observations. If intermediate reports are missing, a later stage establishes completion of prior stages at the time of observation. The event and reading endpoints retain the underlying history.

A cancel before any dispatch reservation closes the intent with terminalReason `cancelledBeforeDispatch` and no reported execution. Otherwise the lease stays held pending matching terminal state, including during outages. See [dispatch](DISPATCH.md). After a reboot a suspended job requires explicit resume. Fault reset never resumes the prior job. Check the new idle snapshot before submitting another start.

## Verification

Build BrewIoT.Server.slnf, run both test projects and follow [database smoke instructions](DATABASE.md) on temporary SQLite and disposable PostgreSQL. Run `python3 scripts/smoke-sessions.py` for authenticated Razor forms over HTTPS. Smoke tests use ephemeral role tokens. They verify access control, draft preservation, remapped links, stale and archived edits, policy intent and blocked offline jobs. Run the [Aspire smoke workflow](ASPIRE.md) for live authenticated dispatch with a simulated controller.

See [monitoring](MONITORING.md#read-contract) for the v1 snapshot, history and SignalR contracts.

## Recipe editor

Under `/api/v1`, use `GET /recipes?allVersions=true&search=amber` to search revision names case-insensitively. The default list returns the latest revision per recipe.

Operators save a draft with `PUT /versions/{id}/draft` using `DraftEdit` (concurrency token, name, description, notes and profile). The server validates and commits the merged revision atomically. Keep stage IDs when reordering to preserve ingredient references. Reload after a conflict. Published revisions are immutable. Use `POST /versions/{id}/draft` to create a new revision.

`POST /devices/{id}/check-profile` checks a fermentation profile against controller capabilities without starting a job. Dispatch repeats validation. Timeline durations cover planned holds only and exclude the time to reach and stabilise at each target.
