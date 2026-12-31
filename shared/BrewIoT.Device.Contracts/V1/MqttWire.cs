using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace BrewIoT.Device.Contracts.V1;

public sealed record Publication(string Topic, int Qos, bool Retain, byte[] Payload);

public static class MqttWire
{
    public static bool ValidPolicy(string mode, long timeout, long? maximum) =>
        timeout is >= 15 and <= 86400 && mode is "continue" or "pause" &&
        (maximum == null || mode == "continue" && maximum >= timeout && maximum <= 2592000);

    public const int ReportLimit = 4096;
    private static CommandJson Json => CommandJson.Default;

    public static Publication Encode(IDeviceMessage message)
    {
        var channel = Validate(message);
        var rule = Topics.Rule(channel);
        var payload = message is StartJobCommand start ? StartJobWire.Encode(start)
            : JsonSerializer.SerializeToUtf8Bytes(message, Json.GetTypeInfo(message.GetType())!);
        if (payload.Length > Limit(channel)) throw new JsonException("MQTT payload too large.");
        return new(Topics.For(message.DeviceId, channel), rule.Qos, rule.Retain, payload);
    }

    public static Publication LastWill(Guid device, Guid boot, Guid session) =>
        Encode(new Availability(1, device, boot, session, false));

    public static IDeviceMessage ReadReport(Channel channel, string topic, int qos, bool retained, ReadOnlySpan<byte> payload)
    {
        if (channel == Channel.Command) throw new JsonException("Commands require a device and a trusted clock.");
        var id = Check(channel, topic, qos, retained, payload);
        IDeviceMessage message = channel switch
        {
            Channel.Availability => Read(payload, Json.Availability),
            Channel.Capabilities => Read(payload, Json.Capabilities),
            Channel.State => Read(payload, Json.DeviceState),
            Channel.Telemetry => Read(payload, Json.Telemetry),
            Channel.ServerHeartbeat => Read(payload, Json.ServerHeartbeat),
            Channel.DeviceHeartbeat => Read(payload, Json.DeviceHeartbeat),
            Channel.Acknowledgement => Read(payload, Json.Acknowledgement),
            Channel.Event => Read(payload, Json.DeviceEvent),
            _ => throw new JsonException("Unknown channel.")
        };
        if (message.DeviceId != id || Validate(message) != channel) throw new JsonException("Mismatched report.");
        return message;
    }

    public static IDeviceCommand ReadCommand(Guid device, Guid? activeJob, DateTimeOffset? trustedUtc,
        string topic, int qos, bool retained, ReadOnlySpan<byte> payload)
    {
        if (Check(Channel.Command, topic, qos, retained, payload) != device)
            throw new JsonException("Wrong command destination.");
        using var document = JsonDocument.Parse(payload.ToArray(), new JsonDocumentOptions { MaxDepth = 8 });
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
            throw new JsonException("Missing command discriminator.");
        IDeviceCommand command = type.GetString() switch
        {
            "startJob" => StartJobWire.Decode(payload),
            "configurePolicy" => Read(payload, Json.ConfigurePolicyCommand),
            _ => Read(payload, Json.ControlCommand)
        };
        Validate(command);
        ValidateDelivery(command, device, activeJob, trustedUtc);
        return command;
    }

    public static void ValidateDelivery(IDeviceCommand command, Guid device, Guid? activeJob, DateTimeOffset? trustedUtc)
    {
        if (command.DeviceId != device || trustedUtc is not { } now || now.Offset != TimeSpan.Zero ||
            now < command.IssuedAtUtc || now >= command.ExpiresAtUtc)
            throw new JsonException("Command identity or validity window rejected.");
        if (command is ControlCommand { JobId: Guid job } && job != activeJob ||
            command is ConfigurePolicyCommand && activeJob != null ||
            command is StartJobCommand start && activeJob != null && activeJob != start.JobId)
            throw new JsonException("Command conflicts with local job.");
    }

    static T Read<T>(ReadOnlySpan<byte> bytes, JsonTypeInfo<T> type) where T : class =>
        JsonSerializer.Deserialize(bytes, type) ?? throw new JsonException("Missing message.");

    static int Limit(Channel channel) => channel == Channel.Command ? StartJobWire.MaxBytes : ReportLimit;

    static Guid Check(Channel channel, string topic, int qos, bool retained, ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty || payload.Length > Limit(channel)) throw new JsonException("Invalid payload size.");
        return Topics.Validate(topic, channel, qos, retained);
    }

    static bool Code(string value) => value is { Length: > 0 and <= 64 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    static bool References(Guid? job, Guid? stage) =>
        job != Guid.Empty && stage != Guid.Empty && (stage == null || job != null);

    static Channel Validate(IDeviceMessage message)
    {
        if (message.SchemaVersion != 1 || message.DeviceId == Guid.Empty)
            throw new JsonException("Invalid version or device ID.");
        if (message is IDeviceCommand command &&
            (command.CommandId == Guid.Empty || command.ExpiresAtUtc <= command.IssuedAtUtc))
            throw new JsonException("Invalid command ID or validity window.");

        return message switch
        {
            StartJobCommand => Channel.Command, // StartJobWire validates the step graph.
            ControlCommand c when c.Type is "pauseJob" or "resumeJob" or "cancelJob" or "resetFault" &&
                c.JobId is Guid job && job != Guid.Empty => Channel.Command,
            ControlCommand c when c.Type == "requestState" && c.JobId == null => Channel.Command,
            ConfigurePolicyCommand p when p.Type == "configurePolicy" && p.RevisionNumber > 0 &&
                ValidPolicy(p.LossMode, p.LossTimeoutSeconds, p.ContinueMaxOfflineSeconds)
                => Channel.Command,
            Availability a when a.BootId != Guid.Empty && a.SessionId != Guid.Empty => Channel.Availability,
            Capabilities c when Code(c.Platform) && Code(c.FirmwareVersion) && c.ProtocolVersion == 1 &&
                c.MinimumC < c.MaximumC && c.MinimumC >= -273.15m => Channel.Capabilities,
            DeviceState s when s.BootId != Guid.Empty && s.EventId != Guid.Empty && s.Sequence >= 0 &&
                References(s.JobId, s.StageId) && s.PolicyRevision is null or > 0 &&
                s.AccumulatedHoldSeconds >= 0 && s.FaultFlags >= 0 &&
                (s.StagePhase == null || s.Status == "running" && s.StagePhase is "holding" or "reaching") &&
                s.Status switch
                {
                    "idle" => s.JobId == null,
                    "starting" or "running" or "paused" or "completed" or "cancelled" => s.JobId != null,
                    "faulted" => true,
                    _ => false
                } => Channel.State,
            Telemetry t when t.BootId != Guid.Empty && t.Sequence >= 0 && References(t.JobId, t.StageId) &&
                t.HeatingTenThousandths is >= 0 and <= 10000 && t.CoolingTenThousandths is >= 0 and <= 10000 &&
                t.FaultFlags >= 0 => Channel.Telemetry,
            DeviceHeartbeat h when h.BootId != Guid.Empty && h.SessionId != Guid.Empty &&
                h.Sequence >= 0 && h.Challenge != Guid.Empty => Channel.DeviceHeartbeat,
            ServerHeartbeat h when h.BootId != Guid.Empty && h.SessionId != Guid.Empty &&
                h.Sequence >= 0 && h.Challenge != Guid.Empty && h.ServerSessionId != Guid.Empty => Channel.ServerHeartbeat,
            Acknowledgement a when a.BootId != Guid.Empty && a.CommandId != Guid.Empty && a.JobId != Guid.Empty &&
                a.StateSequence >= 0 && Code(a.ReasonCode) => Channel.Acknowledgement,
            DeviceEvent e when e.BootId != Guid.Empty && e.EventId != Guid.Empty && e.Sequence >= 0 &&
                References(e.JobId, e.StageId) && Code(e.EventType) && (e.ReasonCode == null || Code(e.ReasonCode))
                => Channel.Event,
            _ => throw new JsonException("Invalid MQTT message fields.")
        };
    }
}
