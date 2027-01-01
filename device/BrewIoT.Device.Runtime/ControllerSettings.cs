using System.Text.Json;
using System.Text.Json.Serialization;
using BrewIoT.Device.Core;

namespace BrewIoT.Device.Runtime;

public sealed record ControllerSettings(Max31865Settings Sensor, OutputSettings Heating, OutputSettings Cooling,
    int MinimumOnSeconds, int MinimumOffSeconds, SafetySettings Safety)
{
    public ControlLimits CreateLimits()
    {
        if (Safety is null) throw new ArgumentException("Safety settings are required.");
        if (Cooling.Compressor && (MinimumOnSeconds <= 0 || MinimumOffSeconds <= 0))
            throw new ArgumentException("Compressor minimum on and off times must be positive.");
        return new ControlLimits(Safety.MinimumC, Safety.MaximumC,
            TimeSpan.FromSeconds(Safety.SampleLifetimeSeconds), TimeSpan.FromSeconds(Safety.WatchdogTimeoutSeconds),
            TimeSpan.FromSeconds(MinimumOnSeconds), TimeSpan.FromSeconds(MinimumOffSeconds),
            Heating.Mode == OutputMode.Disabled ? 0 : 1, Cooling.Mode == OutputMode.Disabled ? 0 : 1);
    }

    public static ControllerSettings Load(string path)
    {
        var options = new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false,
            RespectRequiredConstructorParameters = true,
            Converters = { new JsonStringEnumConverter<OutputMode>(allowIntegerValues: false) }
        };
        using var file = File.OpenRead(path);
        var settings = JsonSerializer.Deserialize<ControllerSettings>(file, options);
        if (settings is not { Sensor: not null, Heating: not null, Cooling: not null })
            throw new ArgumentException("Sensor, Heating and Cooling are required.");
        settings.Sensor.Validate();
        _ = settings.CreateLimits();
        _ = new DirectionalRegulator(settings.Heating, settings.Cooling);
        return settings;
    }
}

public sealed record SafetySettings(double MinimumC, double MaximumC, int SampleLifetimeSeconds, int WatchdogTimeoutSeconds);

public sealed record Max31865Settings(string Probe, int WireCount, double ReferenceResistanceOhms,
    int SpiBus, int ChipSelect, int FilterHz, double CalibrationOffsetC)
{
    public void Validate()
    {
        if (Probe is not ("Pt100" or "Pt1000") || WireCount is not (2 or 3 or 4) ||
            !double.IsFinite(ReferenceResistanceOhms) || ReferenceResistanceOhms <= 0 ||
            FilterHz is not (50 or 60) || SpiBus < 0 || ChipSelect < 0 || !double.IsFinite(CalibrationOffsetC))
            throw new ArgumentException("Invalid MAX31865 configuration.");
    }
}
