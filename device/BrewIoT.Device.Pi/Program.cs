using System.Device.Spi;
using System.Text.Json;
using BrewIoT.Device.Pi;
using BrewIoT.Device.Runtime;

try
{
    if (args is ["--list-probes"])
    {
        var ids = OneWire.Discover();
        if (ids.Length == 0) throw new InvalidOperationException("No DS18B20 probes found.");
        foreach (var id in ids) Console.WriteLine(id);
        return 0;
    }
    if (args is not ["--check" or "--read-probe", var path])
    {
        Console.Error.WriteLine("Usage: BrewIoT.Device.Pi --list-probes | (--check | --read-probe) appsettings.json");
        return 2;
    }

    var settings = ControllerSettings.Load(path);
    if (args[0] == "--check")
        Console.WriteLine("Configuration valid. No hardware accessed. Equipment limits require review.");
    else
    {
        var celsius = ProbeDiagnostic.Read(settings, SpiDevice.Create, TimeProvider.System);
        Console.WriteLine($"Calibrated temperature: {celsius:F2} °C");
    }
    return 0;
}
catch (Exception ex) when (ex is JsonException or ArgumentException or IOException or UnauthorizedAccessException
    or InvalidDataException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
