using System.Text.Json;

namespace BrewIoT.Device.Contracts.V1;

public enum Channel
{
    Availability, Capabilities, State, Telemetry, Command, ServerHeartbeat, DeviceHeartbeat, Acknowledgement, Event
}

public readonly record struct TopicRule(string Suffix, int Qos, bool Retain, bool FromServer = false);

public static class Topics
{
    const string Prefix = "brew/v1/devices/";

    public static TopicRule Rule(Channel channel) => channel switch
    {
        Channel.Availability => new("availability", 1, true),
        Channel.Capabilities => new("capabilities", 1, true),
        Channel.State => new("state", 1, true),
        Channel.Telemetry => new("telemetry", 0, false),
        Channel.Command => new("command", 1, false, true),
        Channel.ServerHeartbeat => new("heartbeat/server", 0, false, true),
        Channel.DeviceHeartbeat => new("heartbeat/device", 0, false),
        Channel.Acknowledgement => new("acknowledgement", 1, false),
        Channel.Event => new("event", 1, false),
        _ => throw new ArgumentOutOfRangeException(nameof(channel))
    };

    public static string For(Guid deviceId, Channel channel) => deviceId == Guid.Empty
        ? throw new ArgumentException("Device ID required.")
        : $"{Prefix}{deviceId:D}/{Rule(channel).Suffix}";

    public static string AllDevices(Channel channel) => $"{Prefix}+/{Rule(channel).Suffix}";

    public static string ServerSubscription(Channel channel) => Rule(channel).FromServer
        ? throw new ArgumentException("Only device reports can be subscribed to by the server.")
        : AllDevices(channel);

    public static Guid Validate(string topic, Channel channel, int qos, bool retained)
    {
        var rule = Rule(channel);
        // A retained publication also arrives live with RETAIN cleared on MQTT 3.1.1.
        if (topic.Length != Prefix.Length + 37 + rule.Suffix.Length ||
            !Guid.TryParseExact(topic.AsSpan(Prefix.Length, 36), "D", out var deviceId) || deviceId == Guid.Empty ||
            topic != For(deviceId, channel) || qos != rule.Qos || (retained && !rule.Retain))
            throw new JsonException("Unexpected MQTT topic or delivery flags.");
        return deviceId;
    }
}
