# Monitoring and device diagnostics · BIOT-014

M3 starts this slice from `d9544d8`. [Dispatch](DISPATCH.md) owns the durable state. Aspire is an optional diagnostic destination. The API and controller can continue operating when the dashboard is unavailable.

## Following a device in Aspire

Start the [development stack](ASPIRE.md). In the dashboard select **apiservice**, open structured logs and search for the device UUID. A committed state, event or acknowledgement produces a **Device report** record. Use the trace ID to examine the MQTT receive span and any child command publish span. Search by command ID to find its later acknowledgement in a separate trace. A successful publish only confirms broker delivery.

The API instruments authenticated [MQTT v1](MQTT.md) reports using the BrewIoT.Devices activity source and meter. The spans measure server processing. They cannot tell you how long the controller spent reading a probe or operating a control loop. A future Pi runtime can optionally export local spans through a bounded background exporter to a private authenticated OTLP receiver. Keep remote logging and export off the control loop. Meadow can use the same structured MQTT reports without an OTLP dependency. No dashboard keys or endpoints need to be provisioned on the controller for this workflow.

Use the brewiot.device.reports counter and brewiot.device.lag histogram (seconds) to check traffic and clock skew. The active gauge counts fresh, unarchived devices every 15 seconds. Fault samples count readings with nonzero fault flags. The safety_trips counter counts unique safetyTrip events. MQTT connections, errors by operation and telemetry queue drops have separate counters. Metric dimensions use bounded message kinds and operations. Device, job and command UUIDs belong in traces and logs. Raw MQTT payloads, free-form reasons and credentials are excluded.

## Read contract

Use [reader or operator credentials](OPERATOR-API.md) in the Authorization header over HTTPS. The shared OperatorClient exposes SnapshotAsync, ReadingsAsync, BucketsAsync and EventsAsync. The development harness uses a temporary reader secret on loopback.

| GET path under /api/v1 | Behaviour |
| --- | --- |
| jobs | Run ID, batch and controller names, creation time and state, newest first |
| history/settings | Reading retention in days and optional operator-only Aspire origin |
| devices/{id}/snapshot | Presence, last seen, active lease, requested state, fresh device report, most recent historical sample and run summary (batch, current stage, hold duration, target and latest command acknowledgement) |
| devices/{id}/readings | UTC from inclusive and to exclusive, at most one day, ordered by sample time and ID |
| devices/{id}/buckets | Same range semantics, minutes of 1, 5, 15, 60, 360 or 1440, at most 90 days, 1,000 buckets and one million input samples |
| jobs/{id}/events | Event ID, device, job, boot, sequence, stage ID, event type, reason code and timestamps, ordered by occurrence, sequence and ID |

Snapshot requested states use lower camel case. Telemetry over five seconds ahead of server time is discarded before advancing the sequence.

Readings and buckets accept an optional jobId to isolate one run on a controller. Jobs, readings and events accept offset and limit (default 25, maximum 100). Buckets start at from. Missing intervals are omitted. Each bucket includes sample and valid liquid counts, liquid minimum, mean and maximum, mean target and a fault indicator. Null readings do not contribute to averages. Both providers stream the indexed range into bounded accumulators.

Connect SignalR to `/api/v1/live` and stream `Watch(deviceId)` using the constants in Monitoring. Each subscription begins with a DeviceSnapshot and checks for changes every two seconds. Unchanged projections repeat every ten seconds so the [shared watcher](CLIENT-SESSIONS.md) can detect a stalled subscription. Intermediate transitions may coalesce. Use the event query for history. Reconnect by starting a new stream and replacing local state with the first item. An offline or stale report is null. Latest is timestamped history and may still be present. A heartbeat alone does not restore a stale report.

Set `History__RetentionDays` to 1–3650 days, default 90. Once a minute the API deletes up to 512 expired readings per device using sample time. This leaves jobs, events and manual measurements intact. Reducing the period permanently removes older samples. Back up before changing it.

## Verification

Run the provider and API checks in [dispatch verification](DISPATCH.md#verification), plus `dotnet test tests/BrewIoT.Contracts.Tests`. The Aspire smoke script uses SignalR long polling, real Mosquitto and a simulated peer. It checks live and reconnect snapshots and queries history after outages. The CLI archive contains logs and traces. During this test only, the API sends metrics to a temporary loopback OTLP receiver that checks instrument names without storing the payload.
