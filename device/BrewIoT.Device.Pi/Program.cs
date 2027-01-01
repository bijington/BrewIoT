using System.Text.Json;
using BrewIoT.Device.Runtime;

// Static deployment check only. No hardware access until commissioning.
if (args is not ["--check", var path])
{
    Console.Error.WriteLine("Hardware disabled. Usage: BrewIoT.Device.Pi --check appsettings.json");
    return 2;
}

try
{
    ControllerSettings.Load(path);
    Console.WriteLine("Configuration syntax valid. Hardware remains disabled. Equipment limits require review.");
    return 0;
}
catch (Exception ex) when (ex is JsonException or ArgumentException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
