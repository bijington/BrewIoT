# Pi inventory and commissioning plan

**BIOT-026 is partial.** The owner has identified available equipment. Individual settings and load compatibility remain unverified. This plan authorises no wiring, powered checks or use of physical loads. Every pending value blocks approval of the corresponding gate. Record model and manual revision or other evidence alongside each answer. Keep device identifiers and secrets out of source control.

The example temperature and timing limits exercise simulation only. All physical settings below remain pending. The Pi --check command validates [deployment settings](REGULATION.md#deployment-settings) offline. Confirm the chamber fan rating, driver and safe state separately. Identify any required heatsink fan, independent supply, failure detection and run-on time before choosing an adapter.

## What the software establishes

### Single probe diagnostic

BIOT-027 adds a standalone [probe diagnostic](../device/BrewIoT.Device.Pi/ProbeDiagnostic.cs) in place of the unused Pi loop. This does not start the regulator, broker or actuator drivers. The shared runtime still needs a scheduled sensor producer before physical control.

Offline checks from the repository root:

```sh
dotnet test tests/BrewIoT.Device.Pi.Tests
dotnet run --project device/BrewIoT.Device.Pi -- --check device/BrewIoT.Device.Pi/appsettings.example.json
```

Select one sensor in a private copy of the example. Both outputs must be Disabled for a measurement. Existing settings files need an explicit Sensor.Type. Confirm calibration and limits for the selected probe. Only use the following hardware commands on a reviewed, operator-approved sensor bench with physical loads isolated.

**MAX31865** uses `"Type": "MAX31865"` as in the example. Confirm probe type, wire count, reference resistance, SPI bus and chip select, and FilterHz (50 or 60). The diagnostic configures the converter for one conversion and checks configuration readback, completion, the RTD fault bit and fault register against the [MAX31865 register definitions](https://www.analog.com/media/en/technical-documentation/data-sheets/MAX31865.pdf).

**DS18B20** uses the [Linux 1-Wire driver](https://docs.kernel.org/w1/slaves/w1_therm.html). Enable [1-Wire in Raspberry Pi OS](https://www.raspberrypi.com/documentation/computers/configuration.html) and run `dotnet BrewIoT.Device.Pi.dll --list-probes` on the Pi. This lists detected family 28 IDs without choosing a sensor. Replace the entire Sensor object with the following and substitute the exact discovered ID for the placeholder. Keep IDs out of source control.

```json
{
  "Sensor": {
    "Type": "DS18B20",
    "DeviceId": "28-xxxxxxxxxxxx",
    "CalibrationOffsetC": 0
  }
}
```

For either option, run `dotnet BrewIoT.Device.Pi.dll --check appsettings.json` to validate offline. Then `dotnet BrewIoT.Device.Pi.dll --read-probe appsettings.json` requests one conversion. Neither command switches a heater, cooler or fan. The 1-Wire path reads only the selected w1_slave file, requires a successful kernel CRC check and rejects values outside the [DS18B20 range](https://www.analog.com/en/products/ds18b20.html). A missing device fails the command. Both sensor paths reject expired samples and check raw and corrected temperatures against the configured open interval.

Success prints one calibrated °C value and exits 0. Invalid invocation exits 2. A rejected configuration, SPI error or failed measurement exits 1. Record the reading against an independent reference before relying on calibration. A successful conversion alone cannot establish the correct board or probe selection.

Software baseline only, with no Pi execution or physical tests:

- `dotnet build device/BrewIoT.Device.Pi -r linux-arm64` passed with zero warnings or errors.
- `dotnet test tests/BrewIoT.Contracts.Tests --filter 'FullyQualifiedName~LocalControllerTests|FullyQualifiedName~ProfileRunnerTests|FullyQualifiedName~DeviceJournalTests'` passed all 47 selected tests.

## Owner record for BIOT-026

Owner report, 2027-01-01. The deployment file selects one probe at a time. The owner also has 1-Wire probes, with exact models still to confirm. No simultaneous second probe or ambient role is assumed. Record the actual reference resistor and wire count for each pair separately. Keep both outputs disabled until the reviewer confirms each relay against its intended load.

| Item | Details to confirm | Value and evidence |
| --- | --- | --- |
| Controller | Pi model/revision, OS release, architecture, kernel and available interfaces | Raspberry Pi Zero 2 W. Board revision, OS, architecture and interface details pending. |
| Process probe | Model, RTD type, wire count, accuracy class, range and placement | PT100 and PT1000 probes available. Selection, wire counts, ratings and placement pending. |
| Converter | MAX31865 board/revision, actual reference resistance (Ω), tolerance, filter and interface configuration | MAX31865 boards available for both PT100 and PT1000. Board markings, reference values and configuration pending. |
| Ambient | Model, interface, placement, accuracy and whether loss inhibits control | Pending |
| Heating | Equipment and driver models, ratings, polarity, inactive state and behaviour on loss of control | Heater mats and solid-state relays available. Mat and relay labels, input requirements, AC/DC output type and compatibility pending. |
| Cooling | Equipment and driver models, compressor presence, ratings, polarity, inactive state and behaviour on loss of control | Existing cooler box assembly and solid-state relays available. Cooling technology, relay specifications and compatibility pending. |
| Independent protection | Rated cut-out and trip point, electrical protection, enclosure, isolation and interlock review | Pending |
| Local stop and watchdog | Physical stop, independent inhibition on process hang, reset authority and feedback available | Pending |
| Review plan | Owner, qualified reviewer and competence, scope, planned review date, evidence location and approval responsibilities | Owner or friend proposed for electrical review. Confirm reviewer, relevant competence, scope, date and sign-off before any physical tests. |

For each absent feature record the owner's explicit decision and the reviewed consequence. Close BIOT-026 only after the owner confirms the inventory, limits, criteria and qualified review plan with a date and evidence reference. Resolve any conflicts before starting BIOT-027.

### Wiring documentation for BIOT-027

Keep editable diagrams and rendered copies under `docs/` and link them from the README. Start with a system overview. Once the exact components are confirmed, document the Pi Zero 2 W header pin numbers and GPIO names, each MAX31865 board and probe variant, the circulation fan, and each relay and load separately. Show power domains, independent protection and the physical stop. Reference the specific manufacturer drawings and record diagram revisions and review status. Keep drafts clearly marked until the qualified reviewer verifies the installation against the drawings.

### Limits to agree before implementation

| Quantity | Required record | Approved values and source |
| --- | --- | --- |
| Temperature | Valid reading interval and permitted targets (°C), alarm and independent trip thresholds (°C) | Pending |
| Calibration | Per probe, reference instrument and uncertainty, test points across operating range, maximum absolute error and drift (°C), recheck interval | Pending |
| Control | Sample period, maximum jitter, sample lifetime, loop timeout, independent watchdog timeout (ms) | Pending |
| Stop | Maximum time to independently observed inactive state (ms) per fault, stop and watchdog scenario | Pending |
| Heater | Minimum on and off (s), maximum continuous on (s), duty (%) and window (s), restart restrictions | Pending |
| Cooler | Minimum on and off (s), maximum continuous on (s), duty (%) and window (s), restart restrictions | Pending |
| Thermal trial | Test medium, volume (L), ambient range, profile, settling time, tracking band, peak overshoot/undershoot (°C), hold duration | Pending |

The regulator shares one minimum on/off pair across directions. Check both equipment specifications before relying on it. If timing or duty requirements cannot be represented, keep that output disabled and resolve the gap in BIOT-027. A demand fraction does not establish a physical duty cycle. Never rapidly PWM a compressor. Safety shutdown takes priority over minimum run time.

## Evidence required at later gates

Follow [specification §9](SPECIFICATION.md#9-physical-control-and-safety-p0-release-gate). Obtain qualified review of the proposed bench setup and operator approval before powered testing. Use simulation first, then a controlled bench isolated from process loads. Require independent safety sign-off, successful bench evidence and explicit operator approval before any real load.

| Scenario | Pass criteria |
| --- | --- |
| Boot, restart, pause, cancellation, completion | Zero unintended active intervals on either output. Restart remains inhibited until authorised recovery and preflight. |
| Sensor calibration | Record UTC, reference, raw and corrected °C at each agreed point per probe. Absolute corrected error plus measurement uncertainty stays within tolerance. Repeat readings meet the drift limit. |
| Missing, disconnected, frozen, non-finite, out-of-range or stale sample | Verify the agreed detection method for each fault, including fresh timestamps on a stuck reading. Reject readings at either open range boundary and at the sample lifetime. No stale demand survives a trip. |
| Direction change and repeated demand | Zero overlap. Timestamped transitions satisfy each approved ordinary run, rest, duty and restart limit. A safety stop cuts short even a minimum run. |
| Loop stall, process loss, output failure, independent trip | Verify actual inhibition independently within each approved deadline. Record unknown output state as failure. A software acknowledgement alone cannot pass. |
| API loss, broker loss, blocked telemetry and offline local stop | Both connectivity policies behave as configured within cadence limits. Local stop overrides either policy within deadline and stays latched through reconnect and restart. |
| BIOT-029 controlled thermal trial | Compare independent readings with the target over time. Settling time and peak excursions meet approved limits, every settled hold sample stays in band for the agreed duration, and no protection limit is breached. |

For each case record UTC date, commit, configuration revision, equipment and instrument references, operator, expected limits, observed worst case with units, trace location and pass/fail. Record deviations and repeat affected tests after changes. Keep failed or missing evidence blocking. Record reviewer and operator decisions, dates and scope separately for bench, thermal trial and release.
