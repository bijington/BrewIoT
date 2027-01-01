using System.Device.Spi;
using BrewIoT.Device.Core;
using BrewIoT.Device.Runtime;
using Iot.Device.Max31865;
using UnitsNet;

namespace BrewIoT.Device.Pi;

public static class ProbeDiagnostic
{
    // One synchronous conversion on the diagnostic thread. Never call from the control loop.
    public static double Read(ControllerSettings settings, Func<SpiConnectionSettings, SpiDevice> open,
        TimeProvider clock, string oneWireRoot = OneWire.DefaultRoot)
    {
        if (settings.Heating.Mode != OutputMode.Disabled || settings.Cooling.Mode != OutputMode.Disabled)
            throw new InvalidOperationException("Disable heating and cooling before running the probe diagnostic.");

        var limits = settings.CreateLimits();
        var sensor = settings.Sensor;
        sensor.Validate();
        var started = clock.GetTimestamp();
        var raw = sensor switch
        {
            Max31865Settings rtd => ReadMax31865(rtd, open),
            Ds18b20Settings digital => OneWire.Read(digital, oneWireRoot),
            _ => throw new NotSupportedException("Unsupported sensor.")
        };
        var corrected = raw + sensor.CalibrationOffsetC;
        if (!double.IsFinite(raw) || raw <= limits.MinimumC || raw >= limits.MaximumC ||
            !double.IsFinite(corrected) || corrected <= limits.MinimumC || corrected >= limits.MaximumC)
            throw new InvalidDataException("Raw or calibrated temperature outside configured limits.");
        if (clock.GetElapsedTime(started) >= limits.SampleLifetime)
            throw new InvalidDataException("Probe conversion exceeded the sample lifetime.");
        return corrected;
    }

    static double ReadMax31865(Max31865Settings sensor, Func<SpiConnectionSettings, SpiDevice> open)
    {
        var wires = sensor.WireCount switch
        {
            2 => ResistanceTemperatureDetectorWires.TwoWire,
            3 => ResistanceTemperatureDetectorWires.ThreeWire,
            4 => ResistanceTemperatureDetectorWires.FourWire,
            _ => throw new ArgumentException("Unsupported wire count.")
        };
        var connection = new SpiConnectionSettings(sensor.SpiBus, sensor.ChipSelect)
        {
            ClockFrequency = Max31865.SpiClockFrequency,
            Mode = Max31865.SpiMode1,
            DataFlow = Max31865.SpiDataFlow
        };
        using var spi = open(connection);
        using var converter = new Max31865(spi,
            sensor.Probe == "Pt100" ? PlatinumResistanceThermometerType.Pt100 : PlatinumResistanceThermometerType.Pt1000,
            wires, ElectricResistance.FromOhms(sensor.ReferenceResistanceOhms),
            sensor.FilterHz == 50 ? ConversionFilterMode.Filter50Hz : ConversionFilterMode.Filter60Hz,
            shouldDispose: false);

        var raw = converter.Temperature.DegreesCelsius;
        // Read back configuration and both RTD bytes. The binding discards the RTD fault bit.
        // After a one-shot only the wire mode and line filter should remain set.
        Span<byte> registers = stackalloc byte[4];
        spi.TransferFullDuplex([0, 0, 0, 0], registers);
        var expected = (sensor.WireCount == 3 ? 0x10 : 0) | (sensor.FilterHz == 50 ? 1 : 0);
        if (registers[1] != expected)
            throw new InvalidDataException("MAX31865 configuration mismatch or incomplete conversion.");
        var faults = converter.Faults;
        if ((registers[3] & 1) != 0 || faults.HighThreshold || faults.LowThreshold || faults.ReferenceInLow || faults.ReferenceInHigh ||
            faults.ResistanceTemperatureDetectorLow || faults.OverUnderVoltage)
            throw new InvalidDataException("MAX31865 reported a probe, reference or voltage fault.");

        return raw;
    }
}
