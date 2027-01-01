# Desktop controller simulator · BIOT-015

M4 starts at `c86033b` on M3. From the repository root with the pinned .NET SDK, run an hour in twelve five-minute steps.

```sh
dotnet run --project device/BrewIoT.Device.Simulator -- 12 300
dotnet run --project device/BrewIoT.Device.Simulator -- 12 300 probe
dotnet run --project device/BrewIoT.Device.Simulator -- 12 300 offline
```

The first argument is the number of steps (1–86,400). The second is simulated seconds per step (1–3,600). Defaults are 12 and 10. Each line contains the topic followed by its v1 JSON payload. The console uses a throwaway ID and starts at the Unix epoch. It opens no network connections. IDs, session nonces and challenges vary between runs. Temperatures and elapsed time are deterministic.

The liquid starts at 19 °C in a 21 °C room. The model approaches equilibrium exponentially with a four-hour time constant. Full signed demand shifts equilibrium by ±12 °C. The demo applies half heating then half cooling to the software model. These are test inputs only. The controller reports idle because no job is running. No GPIO library, hardware adapter, credentials or equipment configuration is required.

The probe scenario injects a missing sample halfway through. Look for null liquidC, nonzero faultFlags and zero output. The offline scenario drops one step of reports and reconnects with a new session and fresh state. The fake link holds at most 64 reports and eight commands. The in-memory store can fail a replacement without losing its previous checkpoint. The reusable core ports remain independent of the console and MQTT.

## Verification

- Run `dotnet test tests/BrewIoT.Contracts.Tests` for model, monotonic time, failure injection, queue and checkpoint tests.
- Run `python3 scripts/check-boundaries.py device/BrewIoT.Device.Core device/BrewIoT.Device.Runtime device/BrewIoT.Device.Simulator shared/BrewIoT.Device.Contracts` after restoring. CI rejects extra package dependencies and unexpected project references.
- Run the [Aspire smoke test](ASPIRE.md) for registration and publishing. The fixture provisions a separate simulator identity in the temporary database. The [persistent MQTT client](DEVICE-MQTT.md) reports simulated readings over mutual TLS and reconnects after broker and API outages. The harness verifies persisted capabilities and observes state and a reading through authenticated SignalR. The separate scripted dispatch peer still supplies job acknowledgements.

[BIOT-016](REGULATION.md) adds the local safety and regulation engine. Run the [BIOT-017 autonomous profile demo](PROFILE-RUNTIME.md) with the profile argument. BIOT-018 exercises the persistent client in the live harness. The harness has no physical commissioning capability.
