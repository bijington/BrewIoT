using System.Globalization;
using System.Text.RegularExpressions;
using BrewIoT.Device.Runtime;

namespace BrewIoT.Device.Pi;

public static class OneWire
{
    public const string DefaultRoot = "/sys/bus/w1/devices";

    public static string[] Discover(string root = DefaultRoot)
    {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException("1-Wire device directory unavailable. Check that 1-Wire is enabled.");
        return Directory.EnumerateDirectories(root)
            .Where(path => Ds18b20Settings.IsDeviceId(Path.GetFileName(path)) && File.Exists(Path.Combine(path, "w1_slave")))
            .Select(path => Path.GetFileName(path))
            .Order(StringComparer.Ordinal).ToArray();
    }

    internal static double Read(Ds18b20Settings sensor, string root)
    {
        // The kernel can return a retained temperature even on a CRC failure.
        var lines = File.ReadAllLines(Path.Combine(root, sensor.DeviceId, "w1_slave"));
        const string bytes = @"(?:[0-9a-fA-F]{2} +){9}";
        if (lines.Length != 2 || !Regex.IsMatch(lines[0], "^" + bytes + @": crc=[0-9a-fA-F]{2} YES$"))
            throw new InvalidDataException("DS18B20 conversion missing or CRC check failed.");
        var value = Regex.Match(lines[1], "^" + bytes + @"t=(-?[0-9]+)$");
        if (!value.Success || !int.TryParse(value.Groups[1].Value, NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var milliC) || milliC is < -55000 or > 125000)
            throw new InvalidDataException("Invalid DS18B20 temperature.");
        return milliC / 1000d;
    }
}
