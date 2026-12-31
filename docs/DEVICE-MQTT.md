# Device MQTT connection · BIOT-018

M4 starts this slice from `550412e`. The [profile runner](PROFILE-RUNTIME.md) owns command decisions and checkpoints. The separate .NET 11 BrewIoT.Device.Mqtt adapter owns MQTTnet and references the runtime. The regulator, wire codec and desktop simulator have no broker dependency. The integration harness composes the adapter with simulated I/O. There is no GPIO or physical commissioning in this slice.

## Hosting

Use one ProfileRunner per provisioned device, backed by a private FileStateStore and a trusted UTC clock. Create a DeviceConnection with the runner, mqtts URI including port, identity directory, platform, firmware and TimeProvider. Supply ca.pem, cert.pem and key.pem outside the repository. The certificate common name must be the runner's lowercase UUID. The broker validates the client certificate and enforces [device ACLs](MQTT.md).

Run and await RunAsync on the transport worker. The control loop continues calling Tick independently. The sampler offers runner.Reading values separately. Keep host credentials and control decisions out of the network callback. On shutdown cancel and await the worker, then dispose the runner.

Each MQTT 3.1.1 connection has a fresh session ID, clean session, offline Last Will and exact subscriptions for that device. The adapter reconnects with jittered backoff capped at 30 seconds. It republishes capabilities and uses heartbeat challenges to detect a fresh API session. A successful handshake enables command processing. A new server session triggers outcome and event replay followed by the current snapshot. Boot ID survives transport reconnects. A reboot still requires explicit recovery.

## Delivery rules

- The inbox holds 16 packets. Overflow abandons the session and leaves reconciliation to the next connection. The latest sample replaces the previous unsent sample. Telemetry may have gaps. Snapshots and readings use a ten-second default cadence with additional snapshots after commands and transitions.
- Valid start, pause, resume and cancel requests are serialized locally. A read-only requestState probe returns fresh state. Policy configuration and operator fault reset are later work. Commands with invalid delivery flags, identity, timestamps or reused IDs with different bytes are discarded. The MQTT 3.1.1 live retain limitation described in [MQTT v1](MQTT.md#delivery-and-freshness) still applies.
- A command outcome shares the checkpoint with the corresponding job transition. An identical unexpired retry returns the original acknowledgement, including its original boot and timestamp. Acceptance records the decision to process an intent. Observe reported state for actual execution or faults. Network acknowledgement alone does not release the lease.
- A device keeps up to 64 command decisions and the latest 64 transition events, including stable event IDs for server deduplication. At capacity only expired decisions can be evicted. A full unexpired journal pauses active execution and refuses further mutations. The event window rolls forward, so a prolonged outage can lose older history. Reconciliation always includes a current snapshot.
- The checkpoint byte ceiling is 128 KiB. A file written before BIOT-018 has no replay history. A failed checkpoint prevents sending a new successful decision. Recovery never counts downtime as hold time.

## Verification

Run `dotnet test tests/BrewIoT.Contracts.Tests` and the [provider suite](RECIPES.md#verification). Run the [isolated Aspire smoke test](ASPIRE.md) for all five live tests. A persistent simulated client stays up through broker and API restarts. During the isolated API outage, a test server uses the temporary API certificate to omit the first ACK subscription, retry the same start and challenge the device with a fresh server session. The test checks the original outcome, uninterrupted progress and ordered event replay. Normal HTTP job start remains disabled pending BIOT-020.
