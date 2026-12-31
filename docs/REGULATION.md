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
