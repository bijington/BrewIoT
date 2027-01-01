# Autonomous fermentation · BIOT-017

This M4 slice starts at `3c8f9d1`. Run the accelerated desktop example from the repository root.

```sh
dotnet run --project device/BrewIoT.Device.Simulator -- profile
```

The demo uses an in-memory checkpoint, virtual clock and the software plant. It prints every change between reaching and holding for a 19 °C primary stage, a 21 °C rest and a 15 °C chill. A complete run takes 3 hours 26 minutes of virtual time. These short holds and the plant settings are test fixtures. The website does not start this demo.

## Execution

StageTimer and [local regulation](REGULATION.md) remain in the .NET Standard core. The .NET 11 device runtime combines them with the v1 [executable snapshot](CONTRACTS.md) and local file storage. It references only Core and Device.Contracts. The simulator and subsequent Pi adapter can share it without either depending on the other.

Provision one ProfileRunner and one controller per device. Use [OpenConnectedAsync](DEVICE-MQTT.md#offline-behaviour--biot-019) to restore installed settings for networked controllers. Standalone simulations supply their own revision. StartAsync copies the wire command, checks identity, expiry, ordered steps, time ranges, temperature limits and capabilities for every stage, and saves acceptance before enabling output. Auto requires both directions. A heat or cool stage suppresses the other direction. Only fermentation, conditioning and cold crash are accepted. Duplicate active starts and a replay of the last job or command are refused. The [BIOT-018 journal](DEVICE-MQTT.md) handles durable MQTT outcomes and replay.

Call Tick from the local control loop. It uses the same validated reading as the regulator. Observe these timing rules.

- FromTarget requires continuous stabilisation inside the inclusive tolerance band. Only intervals with both observations in band earn hold time. Leaving the band preserves earned hold and requires stabilisation again.
- FromStageStart counts powered time immediately. The reach timeout, when configured, still applies until initial acquisition. Each new stage begins at zero with no overshoot carried forward.
- Pause disables output immediately and freezes progress at the last tick. Resume repeats local preflight and reacquires the band for both modes. A pause preserves the remaining reach budget. Cancellation, completion and faults disable the controller.
- The simulated watchdog can stop demand independently of the next tick. No networking or disk operations run inside Tick.

## Persistence and limitations

Use FileStateStore with a private, existing local directory and one writer. A single worker writes bounded, checksummed checkpoints in order, flushes a sibling temporary file and replaces the old file. The checksum detects accidental damage. It does not authenticate an untrusted file. Keep the directory protected. Queue saturation or a reported write failure stops control and faults the runner.

Transitions and periodic progress (once per minute of active ticks) enqueue checkpoints. Await FlushAsync outside the regulator before reporting durable outcomes. An abrupt loss can discard progress since the last completed write. OpenAsync starts with outputs disabled. A nonterminal checkpoint enters RecoveryRequired, even if the start command has since expired. An operator must explicitly resume and pass preflight. No elapsed downtime counts. Terminal records stay terminal. Corrupt or incompatible checkpoints fail to open. Hardware power-loss behaviour and storage durability still require Pi bench validation.

Run `dotnet test tests/BrewIoT.Contracts.Tests --filter FullyQualifiedName~ProfileRunnerTests` for deterministic timing, cancellation during blocked persistence, command expiry, delayed recovery, fault and real temporary-file tests. CI also executes the demo and checks project dependency boundaries.

On boot the controller latches checkpoint faults even for idle and finished jobs. A local stop requires explicit local recovery before a new start or resume. Recovery itself never starts a stage.
