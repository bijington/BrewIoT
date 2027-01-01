# Device MQTT connection · BIOT-018

M4 starts this slice from `550412e`. The [profile runner](PROFILE-RUNTIME.md) owns command decisions and checkpoints. The separate .NET 11 BrewIoT.Device.Mqtt adapter owns MQTTnet and references the runtime. The regulator, wire codec and desktop simulator have no broker dependency. The integration harness composes the adapter with simulated I/O. There is no GPIO or physical commissioning in this slice.

## Hosting

Use one ProfileRunner per provisioned device, backed by a private FileStateStore and a trusted UTC clock. Create a DeviceConnection with the runner, mqtts URI including port, identity directory, platform, firmware and TimeProvider. Supply ca.pem, cert.pem and key.pem outside the repository. The certificate common name must be the runner's lowercase UUID. The broker validates the client certificate and enforces [device ACLs](MQTT.md).

Run and await RunAsync on the transport worker. The control loop continues calling Tick independently. The sampler offers runner.Reading values separately. Keep host credentials and control decisions out of the network callback. On shutdown cancel and await the worker, then dispose the runner.

Each MQTT 3.1.1 connection has a fresh session ID, clean session, offline Last Will and exact subscriptions for that device. The adapter reconnects with jittered backoff capped at 30 seconds. It republishes capabilities and uses heartbeat challenges to detect a fresh API session. A successful handshake enables command processing. A new server session triggers outcome and event replay followed by the current snapshot. Boot ID survives transport reconnects. A reboot still requires explicit recovery.

## Delivery rules

- The inbox holds 16 packets. Overflow abandons the session and leaves reconciliation to the next connection. The latest sample replaces the previous unsent sample. Telemetry may have gaps. Snapshots and readings use a ten-second default cadence with additional snapshots after commands and transitions.
- Valid start, pause, resume and cancel requests are serialized locally. A read-only requestState probe returns fresh state. Policy delivery follows the [offline rules](#offline-behaviour--biot-019). The job-bound resetFault command requires a fresh connection, disabled outputs and a valid local sample. Sensor and reach-timeout faults can be acknowledged remotely. A local stop, driver, watchdog, clock or storage failure requires local intervention. Fault flags survive checkpoint restart. A successful reset returns to idle without starting a job. Commands with invalid delivery flags, identity, timestamps or reused IDs with different bytes are discarded. The MQTT 3.1.1 live retain limitation described in [MQTT v1](MQTT.md#delivery-and-freshness) still applies.
- A command outcome shares the checkpoint with the corresponding job transition. An identical unexpired retry returns the original acknowledgement, including its original boot and timestamp. Acceptance records the decision to process an intent. Observe reported state for actual execution or faults. Network acknowledgement alone does not release the lease.
- A device keeps up to 64 command decisions and the latest 64 transition events, including stable event IDs for server deduplication. At capacity only expired decisions can be evicted. A full unexpired journal pauses active execution and refuses further mutations. The event window rolls forward, so a prolonged outage can lose older history. Reconciliation always includes a current snapshot.
- The checkpoint byte ceiling is 128 KiB. A file written before BIOT-018 has no replay history. A failed checkpoint prevents sending a new successful decision. Recovery never counts downtime as hold time.

## Offline behaviour · BIOT-019

Starting checkout `a3c5ef3`. Use `ProfileRunner.OpenConnectedAsync` for MQTT. The revision argument of `OpenAsync` is reserved for standalone simulation. A networked runner starts with no installed revision until a policy has been saved locally. Earlier nonterminal checkpoints without a policy cannot be resumed through this path.

1. Registration proposes Pause after 30 seconds. Confirm or change this with an authenticated policy PUT. Revision 1 is never sent automatically. The latest requested revision waits for a fresh idle or terminal report, no lease and no fault.
2. On eligible contact the server reserves a non-retained configurePolicy command in the state transaction. Its ID is the immutable policy ID. The two-minute delivery window starts then. Up to three attempts use the same bytes and require fresh state. After expiry or rejection inspect the controller and submit a new revision if needed.
3. The device accepts only increasing revisions while idle. The checkpoint atomically stores the full settings and receipt. A retry within the delivery window returns the saved decision. Expiry ends delivery, while installed settings survive reboot. A late ACK updates only its own revision.
4. Compare `revisionNumber` and `lastAcknowledgedRevision` on GET `/api/v1/devices/{id}/policy`. A newer request is pending confirmation. Check live `report.policyRevision` for the installed revision. Offline or stale state cannot confirm it. Web and MAUI controls are scoped to BIOT-023.

Loss time is measured on the local monotonic clock from the last accepted challenge response. Only verified replies refresh the deadline. The default heartbeat interval is ten seconds. Loss thresholds accept 15–86,400 seconds. Continue accepts an optional maximum from the threshold to 2,592,000 seconds (30 days), including the grace period. Null allows the active job to continue without a network deadline. The bounds are implementation choices for v1.

Pause at the threshold, or Continue at its configured maximum, disables output and freezes progress. The journal records a paused event with reason `ConnectivityLost`. A late heartbeat cannot erase that transition. Reconnection and reboot both require explicit resume of a suspended job with fresh API contact and local preflight. New starts require a matching installed revision and fresh contact. Local faults and stop always take precedence.

## Verification

Run `dotnet test tests/BrewIoT.Contracts.Tests` and the [provider suite](RECIPES.md#verification). Run the [isolated Aspire smoke test](ASPIRE.md) for all five live tests. A persistent simulated client stays up through broker and API restarts. During the isolated API outage, a test server uses the temporary API certificate to omit the first ACK subscription, retry the same start and challenge the device with a fresh server session. The test checks the original outcome, uninterrupted progress and ordered event replay. The [job workflow](OPERATOR-API.md#job-execution--biot-020) also exercises authenticated HTTP commands, simulated reboot and recovery.
