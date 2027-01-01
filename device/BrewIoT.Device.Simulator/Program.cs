using BrewIoT.Device.Runtime;
using System.Text;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Core;
using BrewIoT.Device.Simulator;

if (args is ["profile", var path])
{
    try { return await ProfileDemo.RunAsync(ControllerSettings.Load(path)); }
    catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException or InvalidDataException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine(ex.Message);
        return 2;
    }
}
if (args is ["profile"]) return await ProfileDemo.RunAsync();

if (args.Length > 3 || !int.TryParse(args.ElementAtOrDefault(0) ?? "12", out var steps) || steps is < 1 or > 86400 ||
    !int.TryParse(args.ElementAtOrDefault(1) ?? "10", out var seconds) || seconds is < 1 or > 3600 ||
    (args.Length == 3 && args[2] is not ("probe" or "offline")))
{
    Console.Error.WriteLine("Usage: simulator profile [appsettings.json] | [steps 1..86400] [seconds-per-step 1..3600] [probe|offline]");
    return 2;
}

var device = new SimulatedDevice(Guid.NewGuid(), DateTimeOffset.UnixEpoch);
void Drain()
{
    while (device.Link.TryRead(out var report))
    {
        var packet = MqttWire.Encode(report);
        Console.WriteLine($"{packet.Topic} {Encoding.UTF8.GetString(packet.Payload)}");
    }
}

Drain();
for (var i = 0; i < steps; i++)
{
    var inject = i == steps / 2;
    device.Failure = inject && args.ElementAtOrDefault(2) == "probe" ? SensorFailure.Missing : SensorFailure.None;
    if (inject && args.ElementAtOrDefault(2) == "offline") device.Link.Disconnect();
    device.Step(TimeSpan.FromSeconds(seconds), new ThermalDemand(i < steps / 2 ? 0.5m : -0.5m));
    if (!device.Link.Connected)
    {
        Console.Error.WriteLine($"Simulated outage dropped {device.Link.Dropped} reports.");
        device.Reconnect();
    }
    Drain();
}
return 0;
