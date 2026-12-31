# BIOT-006 · Contract boundaries

For current transport and delivery requirements see [MQTT v1](MQTT.md). This first slice specifies a job selection and the executable start message. It introduces no v1 endpoint, subscription, publisher, hardware adapter or database change. Sending either JSON example to the existing API cannot start a controller.

## Ownership

| Boundary | Responsibility |
|---|---|
| Web and MAUI → Shared.Models | Both typed clients use the same device, reading and recipe types. Legacy routes retain integer keys and numeric enums. The new HTTP types live in `BrewIoT.Shared.Models.Http.V1` and use source-generated JSON metadata for native compilation. |
| API → Data | `LegacyProjections` translates database columns to response DTOs in LINQ. LegacyJobRecorder owns the old association check and never dispatches. Persistence types stay internal to the server boundary. |
| Device.Contracts | Independent .NET 11 MQTT payload codec for future server and Pi adapters. It references neither the full recipe model nor a broker client. Controller transport and topic rules follow in BIOT-012 and BIOT-018. |
| Device.Core | Package-free .NET Standard 2.1 clock, sampled temperature and local output ports. Time since sampling uses the same monotonic clock, while UTC is for correlation. Signed demand spans −1 through +1, with zero as default. It is not a remote command or a relay duty cycle. |

Neither the API nor the Pi host consumes the new command yet. Attach adapters when their consumers exist. The current Device.Api HTTP polling prototype is outside the execution core. Keep the shared authenticated HTTP/SignalR client work in BIOT-021. Defer policy, transport, checkpoint implementations, sensor validity and interlock behaviour to M4.

## HTTP v1

Planned `POST /api/v1/jobs` body is limited to 1,024 UTF-8 bytes by `JobJson.ReadStart`.

```json
{"deviceId":"12121212-1111-1111-1111-111111111111","batchId":"23232323-2222-2222-2222-222222222222"}
```

Both IDs must be non-empty UUIDs. The API will resolve the published recipe version, approved profile and acknowledged device policy, and check operator permissions, availability and compatibility. Clients cannot inject a snapshot. A 202 JobReceipt contains jobId and commandId and represents a durable intent only. Physical acceptance requires a separate device acknowledgement.

Use camelCase JSON and stable lower-camel codes. ApiError contains a code (1–64 characters), a message (1–500) and an optional field path (up to 200). Clients branch on codes, never display text. Planned mappings include 400 invalidRequest for malformed input, 409 deviceBusy for conflicts, and 422 invalidSelection for incompatible selections. Authentication and authorisation remain separate 401/403 responses. Enforce body limits in the transport before buffering in addition to codec checks.

## MQTT v1

`StartJobWire.Encode` and `Decode` are the entry points. The JSON fields follow [specification §7](SPECIFICATION.md#7-mqtt-contract-p0). All envelope fields are required. Only reachTimeoutSeconds is optional on a step. Reject duplicate, unknown, missing required or incorrectly cased fields. Reject other schema versions, numeric enum values and unrecognised codes. Add incompatible formats under a new version.

| Data | Wire rule |
|---|---|
| Envelope | schemaVersion 1, type startJob, non-empty command/device/job/batch/recipeVersion/profile UUIDs and a positive devicePolicyRevision |
| Time | issuedAtUtc and expiresAtUtc require explicit ISO 8601 UTC (Z or +00:00), expiry strictly later than issue. Output uses Z. |
| Steps | 1–32, contiguous one-based order, trimmed names of 1–200 characters |
| Phase | fermentation, conditioning or coldCrash only |
| Mode | heat, cool or auto. Timing is fromTarget or fromStageStart. |
| Values | Fixed-point decimal targetC and positive toleranceC fit signed 32-bit milli-Celsius. At most three fractional digits, no exponent. |
| Durations | Integer seconds, positive durationSeconds, non-negative stabilisationSeconds, positive reachTimeoutSeconds when supplied |
| Framing | At most 32 KiB UTF-8, JSON depth 8. Both size and step limits apply. |

The byte and step limits are initial engineering bounds for BIOT-012 review. They do not establish safe physical limits. The codec checks message structure and time ordering only. Before execution the device must independently check freshness against trusted time, identity, policy, limits, command replay and local safety. Never accept retained commands. No manual recipe data or relay controls are present.

## Verification

Run `dotnet test tests/BrewIoT.Contracts.Tests` independently of MAUI and Meadow. After building the server and a native target, run `python3 scripts/check-boundaries.py` to inspect resolved references, then `python3 scripts/smoke-api.py` for the isolated legacy HTTP/SQLite round trips. CI splits dependency checks between the runners that restore those projects.
