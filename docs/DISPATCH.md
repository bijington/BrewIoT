# MQTT dispatch and ingestion · BIOT-013

Based on `8b96ecb` on M3. [MQTT v1](MQTT.md) defines delivery flags and payload limits. The API runs one broker session and one dispatch writer. The [job API](OPERATOR-API.md#job-execution--biot-020) queues authenticated operator commands. The [Aspire harness](ASPIRE.md) uses a simulated peer and a private database.

## From intent to confirmation

1. [RunStore](RUNS.md) queues a start with its immutable snapshot, lease and outbox row. The API subscribes to all device report topics on each connection. A live heartbeat triggers a short-lived requestState probe when the server needs an initial snapshot or the device has a lease. Probes do not affect the job.
2. The controller must answer with a fresh state and increasing sequence. A start needs an idle controller, no reported faults and the matching installed policy revision. The state timestamp must cover the intent and be newer than the previous attempt. A conflicting job blocks delivery. A state already showing the intended job reconciles the pending start without sending it again.
3. DispatchStore locks the controller and commits the state and attempt before non-retained publication. Sent means an attempt was reserved. A crash before publish and a lost broker receipt both leave an unresolved attempt. No network wait holds a database lock.
4. After 10 seconds without confirmation the worker marks the start uncertain. At most three attempts use the same command ID and expiry. Each retry requires fresh state. Exhaustion, expiry and rejection keep the lease. Only a matching fresh terminal state releases it automatically. An idle device alone cannot prove that an in-flight start was never accepted.
5. Cancellation atomically suppresses start retries and queues a cancel for the matching job. The singleton writer serializes cancellation with the commit and publish interval. A delayed start acknowledgement cannot undo cancellation. A cancel acknowledgement alone cannot release the lease. Multiple concurrent API writers are unsupported.
6. The first matching application acknowledgement records its decision against the attempted command. Running as requested state expresses intent. Reported state comes from the device. Historical events are deduplicated by ID and device/boot sequence and cannot change that projection.

## Presence and history

Both providers add DeviceContact. The row stores heartbeat and state timestamps, boot, session, API connection, latest state and sequence counters. A new API connection starts offline even if the previous connection was healthy. Retained replays never refresh presence or trigger dispatch. The current session's offline Last Will invalidates it immediately. Set `Broker__HeartbeatTimeoutSeconds` to 10–300 seconds, default 30. Use authenticated `GET /api/v1/devices/{id}/availability` for deviceId, online and lastSeenUtc. An online response alone never authorizes execution.

Telemetry uses a bounded queue of 256 readings, drained at most 32 per second. Overflow, restart, database failure and stale or duplicate samples can produce gaps. Event and acknowledgement processing bypasses this queue. With clean MQTT sessions the device must replay durable events and command outcomes after interruption. The simulator exercises replay. Physical commissioning remains separate.

## Verification

Run `dotnet test tests/BrewIoT.Recipes.Tests` with the [disposable PostgreSQL configuration](RECIPES.md) to cover migrations, fake-clock expiry, retries, reconnection, conflicting starts, delayed acknowledgements, cancellation, duplicate delivery and terminal reconciliation on both providers. Run `python3 scripts/smoke-api.py` for authorization and offline availability. After building the server, run `python3 scripts/smoke-aspire.py` for the live SQLite round trip through Mosquitto, including duplicate acknowledgements and events, state and telemetry. This harness runs the skipped private database fixture and broker tests.
