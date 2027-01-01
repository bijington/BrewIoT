using System.Device.Spi;
using System.Text.Json;
using BrewIoT.Device.Pi;
using BrewIoT.Device.Runtime;

if (args is not ["--check" or "--read-probe", var path])
{
    Console.Error.WriteLine("Usage: BrewIoT.Device.Pi (--check | --read-probe) appsettings.json");
    return 2;
}

try
{
    var settings = ControllerSettings.Load(path);
    if (args[0] == "--check")
        Console.WriteLine("Configuration valid. No hardware accessed. Equipment limits require review.");
    else
    {
        var celsius = ProbeDiagnostic.Read(settings, SpiDevice.Create, TimeProvider.System);
        Console.WriteLine($"{settings.Sensor.Probe} calibrated temperature: {celsius:F2} °C");
    }
    return 0;
}
catch (Exception ex) when (ex is JsonException or ArgumentException or IOException or UnauthorizedAccessException
    or InvalidDataException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
