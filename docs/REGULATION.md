# Local control · BIOT-016

This M4 slice starts at `d0ac25d`. It runs against the [software plant](SIMULATOR.md) and test doubles only. It does not connect the controller to GPIO or enable job starts.

## Call sequence

Construct LocalController with a monotonic clock, local non-blocking probe, signed output, regulator, watchdog and explicit ControlLimits. Construction requests Stop immediately. A positive limit permits that direction and zero disables it. No hardware tuning, alarm temperatures, relay polarity or compressor timing defaults ship in the core.

- Start requires a fresh measurement and a target strictly inside the configured temperature limits. It arms the watchdog and evaluates the first tick. A successful call can still mean zero demand during the startup off interval.
- Tick runs locally, without network, display or storage calls. Missing, future, regressing, expired and non-finite samples fail closed. A missed deadline, unsafe temperature, invalid target or adapter exception also stops regulation and latches a fault.
- HysteresisRegulator starts at the configured distance from target and requests off on reaching target. The signed demand is clamped per direction. Ordinary cycling observes minimum on time. A direction reversal requests stop first and observes minimum off time before another direction can start. This produces no PWM. Equipment-specific interlocks belong in the physical adapter.
- Disable requests immediate off for pause, cancellation or completion. Stop is the independent local stop entry point and latches a fault. Both bypass cycling delays. ResetFault retries shutdown and leaves the controller disabled. Starting again requires a separate authorized preflight. The job layer will own those decisions.
- Demand describes the requested output. A StopFailed flag means physical state is unknown. Inspect LastError locally. A failed off request leaves an armed watchdog in place.

The watchdog deadline is capped by the sample's remaining lifetime. The simulated watchdog observes virtual clock advances independently of Tick. A hardware implementation must independently inhibit outputs even if software hangs. No callback, lock or process can guarantee physical isolation.

## Verification and release gate

Run `dotnet test tests/BrewIoT.Contracts.Tests --filter FullyQualifiedName~LocalControllerTests` for deterministic control checks. The tests cover boot, timing, reversal, output bounds, missed ticks, sensor faults, failed output writes, stop failure and explicit reset. All temperatures, intervals and fractions in tests are fixtures.

Physical loads remain out of scope. Commissioning requires verified polarity, safe boot, watchdog and independent protection, local stop, equipment limits, controlled bench and thermal validation and operator sign-off.

## Deployment settings

Start with the [disabled example](../device/BrewIoT.Device.Pi/appsettings.example.json). Keep the deployment copy outside source control. The Pi --check command validates a file and exits without accessing hardware. The simulator accepts the same file and uses the calibration offset, output modes, temperature limits and timing settings. No API, database or website settings are required.

```sh
dotnet run --project device/BrewIoT.Device.Pi -- --check device/BrewIoT.Device.Pi/appsettings.example.json
dotnet run --project device/BrewIoT.Device.Simulator -- profile
```

For a custom simulation append the file path after **profile**. The disabled example fails preflight because the demonstration requires both outputs. To reproduce the built-in simulation, replace the two output objects with these simulation-only values.

```json
{
  "Heating": { "Mode": "Pwm", "Kp": 1, "Ki": 0.001 },
  "Cooling": { "Mode": "OnOff", "DifferentialC": 0.2 }
}
```

- Safety is required. MinimumC and MaximumC are exclusive limits for corrected readings and stage targets. SampleLifetimeSeconds and WatchdogTimeoutSeconds must be positive integers. The earlier deadline applies. The demo advances ten seconds per tick, so a deadline of ten seconds or less trips the simulated watchdog. The example values are for simulation only. They carry no approval for physical equipment.
- Sensor.Type selects one probe. See the [DS18B20 discovery and settings](PI-COMMISSIONING.md#single-probe-diagnostic) for Linux 1-Wire. MAX31865 is the SPI option with Pt100 or Pt1000, 2/3/4 wires, positive reference resistance in ohms, FilterHz of 50 or 60, nonnegative SPI bus and chip select, and a finite calibration offset in °C. The simulated profile shows both the plant temperature and the corrected probe value. ProbeBuffer applies the offset once, preserving acquisition time. The regulator reads the last complete sample without waiting for a conversion. Missing, failed or non-finite conversions clear it. If conversion stalls, the existing sample lifetime still applies. No physical reading or calibration is performed.
- Disabled requests zero. OnOff uses hysteresis and requires a positive DifferentialC. Mark compressor cooling with Compressor set to true. This requires OnOff and positive MinimumOnSeconds and MinimumOffSeconds. The same minimum times apply to both directions. The check cannot detect undeclared equipment or verify manufacturer limits.
- Pwm represents fractional PID demand. TimeProportional converts that demand into on/off requests with a positive WindowSeconds, sampling duty once per window. Timing is quantised to control ticks (10 seconds in the demo) and subject to controller interlocks. No electrical waveform is generated.
- PID uses Kp > 0 and optional nonnegative Ki and Kd, with °C and seconds as inputs and a unit fraction as output. Integral headroom is bounded. Derivative uses the measured temperature. Reaching or crossing target resets the departing direction. A stop resets both.
- Chamber fan demand follows any nonzero final heating or cooling request, including fractional power. It drops during off intervals and shutdown. This is a request only. A required heatsink fan needs its own equipment review.

The [commissioning gates](PI-COMMISSIONING.md) remain open. No relay, compressor, PWM pin or fan is driven by these commands.
