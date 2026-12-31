# MQTT v1 · BIOT-012

This slice starts from `cdb75ff`. The [wire library](../shared/BrewIoT.Device.Contracts/V1/) has no MQTTnet, EF or hardware dependency. The API hosts the MQTTnet adapter and responds to device heartbeats. The [device adapter](DEVICE-MQTT.md) runs with simulated I/O in the integration harness. See [BIOT-013](DISPATCH.md) for dispatch, persistence and reconciliation. The [job API](OPERATOR-API.md#job-execution--biot-020) checks live state before queuing starts.

## Topics and identities

Use MQTT 3.1.1, one connected client per identity, clean sessions and mutual TLS. Use the exact case-sensitive prefix `brew/v1/devices/{deviceId}/` with a lowercase, hyphenated, non-empty UUID. Payload deviceId must match the topic. Subscribe at the listed QoS.

| Suffix | Publisher | QoS | Retain | Type |
|---|---|---|---|---|
| availability | Device | 1 | Yes | Availability |
| capabilities | Device | 1 | Yes | Capabilities |
| state | Device | 1 | Yes | DeviceState |
| telemetry | Device | 0 | No | Telemetry |
| heartbeat/device | Device | 0 | No | DeviceHeartbeat |
| heartbeat/server | API | 0 | No | ServerHeartbeat |
| command | API | 1 | No | StartJobCommand, ControlCommand or ConfigurePolicyCommand |
| acknowledgement | Device | 1 | No | Acknowledgement |
| event | Device | 1 | No | DeviceEvent |

[Topics.cs](../shared/BrewIoT.Device.Contracts/V1/Topics.cs) defines both delivery rules and the development broker ACL. The API can publish to the two API suffixes and read only device reports. Each provisioned device can publish its reports and read its own commands and server heartbeat. The broker replaces the supplied MQTT username and client ID with the authenticated certificate identity. No wildcard permissions are granted to a device.

For [AppHost development](ASPIRE.md) the optional `Broker__Devices` setting accepts up to 32 comma-separated, distinct, non-empty UUIDs. Default is none. AppHost issues ephemeral certificates with each device UUID as common name and keeps each identity in its own directory beside the API identity under a private temporary parent. The broker receives only the broker directory. The website and MAUI never receive MQTT credentials. This is for isolated testing on a trusted development machine. Neither API registration nor configuring this list provisions production secrets on a controller.

## Payloads

Use UTF-8 JSON, maximum depth 8, schemaVersion 1, camel-case property names, UTC instants with Z or +00:00 and non-negative integer sequences. The [message records](../shared/BrewIoT.Device.Contracts/V1/Messages.cs) define required fields, nullable values and defaults. Unknown and duplicate members are rejected. The development broker packet ceiling is 65,536 bytes including MQTT framing. The application rejects empty payloads, commands over 32,768 bytes and all other payloads over 4,096 bytes.

- Every command carries type, commandId, deviceId, issuedAtUtc and expiresAtUtc. Use [startJob](CONTRACTS.md) for the ordered executable temperature profile only, with 1–32 stages. Each server-issued stage carries its unique run stageId. The field is optional when decoding older snapshots and absent IDs remain null in reports. pauseJob, resumeJob and cancelJob require the active jobId. requestState omits jobId or supplies null. BIOT-020 requires resetFault to carry the specific faulted jobId to prevent clearing a later fault. Older unbound reset messages are rejected. Running state may carry stagePhase (reaching or holding). Update the API and controller together because v1 rejects unknown fields. configurePolicy requires a positive revisionNumber and lossTimeoutSeconds, lossMode pause or continue, and permits a positive continueMaxOfflineSeconds only for continue.
- Use `MqttWire.ReadCommand` with the actual device ID, local active job and trusted UTC instant. The acceptance interval includes issuance and excludes expiry. An unknown clock fails closed. Command identity replay, local policy, capability and safety checks must still pass before any execution. A transport acknowledgement never marks a job accepted. Acknowledgement carries the command ID, boot ID, optional job ID, decision, reasonCode, stateSequence and timestamp.
- State and event include bootId, eventId, sequence, timestamp and job/stage references. A stage requires a job. State uses idle, starting, running, paused, completed, cancelled or faulted. Job events carry eventType and nullable reasonCode. Codes and firmware/platform identifiers are 1–64 ASCII letters, digits, dots, underscores or hyphens.
- Temperatures are fixed-point Celsius with up to three fractional digits. Telemetry uses nullable sensor temperatures and integer heatingTenThousandths and coolingTenThousandths in 0–10000. Treat incoming readings as observations only. A stored state, capability or online message cannot prove current availability.

## Delivery and freshness

Generate a new sessionId per clean connection. Set the retained offline Last Will with `MqttWire.LastWill` **before** connecting. Publish retained online availability with the same deviceId, bootId and sessionId on connect. On graceful shutdown publish offline. On reconnect republish capabilities and state.

MQTT 3.1.1 clears RETAIN on live forwarding, including live copies of retained publications. The API is the sole authorized command writer and always publishes with RETAIN false. Receivers reject retained replays and check topic, QoS, identity, active job and expiry independently. Clean sessions prevent offline queuing. QoS 1 can still duplicate a live message. Never infer execution from a successful publish.

Send a fresh device heartbeat every 10 seconds. `HeartbeatChallenge` creates a one-use nonce and increasing sequence. The API validates the incoming topic, echoes deviceId, bootId, sessionId, sequence and challenge and adds its own timestamp and serverSessionId. The responder ignores duplicates and older sequences in the same session and rejects timestamps 30 seconds old or over 5 seconds ahead. Its per-connection table holds at most 1,024 device sessions. Entries expire from the capacity check after 35 seconds.

Only a matching reply received within 10 seconds can refresh the device's local monotonic deadline. A newer challenge supersedes an unanswered one. Discard the challenge object on reconnect. The exchange proves API reachability to the controller. It does not authorize a start or automatic resume. See [offline behaviour](DEVICE-MQTT.md#offline-behaviour--biot-019) for enforcement.

## Verification

Run `dotnet test tests/BrewIoT.Contracts.Tests` for deterministic codec and fake-clock tests. Five live tests report skipped outside the harness. Build the server and run `python3 scripts/smoke-aspire.py` to run those tests. The harness verifies actual execution from test result files, client and hostname verification, ACL isolation, retained Last Will, clean reconnect and heartbeat recovery after both broker and API outages. During the API outage only, the harness uses the throwaway API certificate to test the API side of the ACL. No physical I/O occurs.
