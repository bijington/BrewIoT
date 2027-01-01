using System.Text.Json.Serialization;

namespace BrewIoT.Device.Contracts.V1;

public interface IDeviceMessage
{
    int SchemaVersion { get; }
    Guid DeviceId { get; }
}

public interface IDeviceCommand : IDeviceMessage
{
    string Type { get; }
    Guid CommandId { get; }
    DateTimeOffset IssuedAtUtc { get; }
    DateTimeOffset ExpiresAtUtc { get; }
}

public sealed record ControlCommand(int SchemaVersion, string Type, Guid CommandId, Guid DeviceId,
    DateTimeOffset IssuedAtUtc, DateTimeOffset ExpiresAtUtc, Guid? JobId = null) : IDeviceCommand;

public sealed record ConfigurePolicyCommand(int SchemaVersion, string Type, Guid CommandId, Guid DeviceId,
    DateTimeOffset IssuedAtUtc, DateTimeOffset ExpiresAtUtc, int RevisionNumber, string LossMode,
    long LossTimeoutSeconds, long? ContinueMaxOfflineSeconds = null) : IDeviceCommand;

public sealed record Availability(int SchemaVersion, Guid DeviceId, Guid BootId, Guid SessionId,
    bool Online) : IDeviceMessage;

public sealed record Capabilities(int SchemaVersion, Guid DeviceId, string Platform, string FirmwareVersion,
    int ProtocolVersion, bool CanHeat, bool CanCool, decimal MinimumC, decimal MaximumC) : IDeviceMessage;

public sealed record DeviceState(int SchemaVersion, Guid DeviceId, Guid BootId, Guid EventId, long Sequence,
    DateTimeOffset Timestamp, string Status, int? PolicyRevision, Guid? JobId, Guid? StageId,
    long AccumulatedHoldSeconds, long FaultFlags, string? StagePhase = null) : IDeviceMessage;

public sealed record Telemetry(int SchemaVersion, Guid DeviceId, Guid BootId, long Sequence,
    DateTimeOffset SampledUtc, Guid? JobId, Guid? StageId, decimal? LiquidC, decimal? AmbientC,
    decimal? TargetC, int HeatingTenThousandths, int CoolingTenThousandths, long FaultFlags) : IDeviceMessage;

public sealed record DeviceHeartbeat(int SchemaVersion, Guid DeviceId, Guid BootId, Guid SessionId,
    long Sequence, Guid Challenge, DateTimeOffset Timestamp) : IDeviceMessage;

public sealed record ServerHeartbeat(int SchemaVersion, Guid DeviceId, Guid BootId, Guid SessionId,
    long Sequence, Guid Challenge, DateTimeOffset Timestamp, Guid ServerSessionId) : IDeviceMessage;

public sealed record Acknowledgement(int SchemaVersion, Guid CommandId, Guid DeviceId, Guid BootId,
    Guid? JobId, bool Accepted, string ReasonCode, long StateSequence, DateTimeOffset Timestamp) : IDeviceMessage;

public sealed record DeviceEvent(int SchemaVersion, Guid DeviceId, Guid BootId, Guid EventId, long Sequence,
    DateTimeOffset Timestamp, Guid JobId, Guid? StageId, string EventType, string? ReasonCode) : IDeviceMessage;

[JsonSerializable(typeof(ControlCommand))]
[JsonSerializable(typeof(ConfigurePolicyCommand))]
[JsonSerializable(typeof(Availability))]
[JsonSerializable(typeof(Capabilities))]
[JsonSerializable(typeof(DeviceState))]
[JsonSerializable(typeof(Telemetry))]
[JsonSerializable(typeof(DeviceHeartbeat))]
[JsonSerializable(typeof(ServerHeartbeat))]
[JsonSerializable(typeof(Acknowledgement))]
[JsonSerializable(typeof(DeviceEvent))]
internal partial class CommandJson;
