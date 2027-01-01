using System.Text.Json;
using System.Text.Json.Serialization;
using BrewIoT.Device.Core;

namespace BrewIoT.Device.Runtime;

public sealed record ControllerSettings(Max31865Settings Sensor, OutputSettings Heating, OutputSettings Cooling,
    int MinimumOnSeconds, int MinimumOffSeconds)
{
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
        if (settings.MinimumOnSeconds < 0 || settings.MinimumOffSeconds < 0 ||
            (settings.Cooling.Compressor && (settings.MinimumOnSeconds == 0 || settings.MinimumOffSeconds == 0)))
            throw new ArgumentException("Invalid cycle limits. Compressor minimum on and off times must be positive.");
        _ = new DirectionalRegulator(settings.Heating, settings.Cooling);
        return settings;
    }
}

public sealed record Max31865Settings(string Probe, int WireCount, double ReferenceResistanceOhms,
    int SpiBus, int ChipSelect, double CalibrationOffsetC)
{
    public void Validate()
    {
        if (Probe is not ("Pt100" or "Pt1000") || WireCount is not (2 or 3 or 4) ||
            !double.IsFinite(ReferenceResistanceOhms) || ReferenceResistanceOhms <= 0 ||
            SpiBus < 0 || ChipSelect < 0 || !double.IsFinite(CalibrationOffsetC))
            throw new ArgumentException("Invalid MAX31865 configuration.");
    }
}
