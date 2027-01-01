using BrewIoT.Device.Runtime;
using Xunit;

namespace BrewIoT.Device.Pi.Tests;

public sealed class OneWireTests : IDisposable
{
    const string Id = "28-00000000000a";
    const string Bytes = "40 01 4b 46 7f ff 0c 10 aa ";
    readonly DirectoryInfo root = Directory.CreateTempSubdirectory("brew-w1-");
    readonly ControllerSettings settings = new(new Ds18b20Settings(Id, 0.25),
        new(), new(), 0, 0, new(-5, 40, 5, 10));

    public void Dispose() => root.Delete(true);

    void Add(string id, string value, string crc = "YES")
    {
        var dir = root.CreateSubdirectory(id);
        File.WriteAllText(Path.Combine(dir.FullName, "w1_slave"), $"{Bytes}: crc=aa {crc}\n{Bytes}t={value}\n");
    }

    double Read() => ProbeDiagnostic.Read(settings, _ => throw new InvalidOperationException("Unexpected SPI access"),
        TimeProvider.System, root.FullName);

    [Fact]
    public void DiscoversOnlySupportedProbesAndNeverSubstitutesAnother()
    {
        Add("28-00000000000b", "19000");
        Add("10-000000000001", "10000");
        Add("28-invalid", "20000");
        root.CreateSubdirectory("28-00000000000c");
        Assert.Throws<DirectoryNotFoundException>(() => Read());
        Add(Id, "-1875");
        Assert.Equal(new[] { Id, "28-00000000000b" }, OneWire.Discover(root.FullName));
        Assert.Equal(-1.625, Read());
    }

    [Theory]
    [InlineData("21000", "NO")]
    [InlineData("21000", "")]
    [InlineData("21.5", "YES")]
    [InlineData("20000 t=30000", "YES")]
    [InlineData("39750", "YES")]
    [InlineData("-5000", "YES")]
    [InlineData("85000", "YES")]
    [InlineData("", "YES")]
    public void RejectsFailedOrUnsafeReadings(string value, string crc)
    {
        Add(Id, value, crc);
        Assert.Throws<InvalidDataException>(() => Read());
    }

    [Theory]
    [InlineData("../28-00000000000a")]
    [InlineData("10-00000000000a")]
    [InlineData("28-xxxxxxxxxxxx")]
    [InlineData("28-00000000000a/")]
    public void RejectsInvalidIds(string id) =>
        Assert.Throws<ArgumentException>(() => new Ds18b20Settings(id, 0).Validate());

    [Fact]
    public void LoadsExplicitSelectionAndRejectsMixedSettings()
    {
        var path = Path.Combine(root.FullName, "settings.json");
        const string json = """
            {
              "Sensor": { "DeviceId": "28-00000000000a", "Type": "DS18B20", "CalibrationOffsetC": 0.25 },
              "Heating": { "Mode": "Disabled" }, "Cooling": { "Mode": "Disabled" },
              "MinimumOnSeconds": 0, "MinimumOffSeconds": 0,
              "Safety": { "MinimumC": -5, "MaximumC": 40, "SampleLifetimeSeconds": 5, "WatchdogTimeoutSeconds": 10 }
            }
            """;
        File.WriteAllText(path, json);
        Assert.Equal(settings.Sensor, ControllerSettings.Load(path).Sensor);
        File.WriteAllText(path, json.Replace("\"CalibrationOffsetC\"", "\"SpiBus\": 0, \"CalibrationOffsetC\""));
        Assert.Throws<System.Text.Json.JsonException>(() => ControllerSettings.Load(path));
    }
}
