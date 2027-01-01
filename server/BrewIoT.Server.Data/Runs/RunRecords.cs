namespace BrewIoT.Server.Data.Runs;

public enum LossMode { Pause, Continue }
public enum BatchStatus { Planned, InProgress, Completed, Archived }
public enum MeasurementType { Gravity, Ph, Volume, Temperature, Other }
public enum RequestedState { DispatchPending, DispatchUncertain, Running, PausePending, CancelPending, Closed, ResumePending }
public enum ReportedState { Idle, Starting, Running, Paused, Completed, Cancelled, Faulted }
public enum StageStatus { Pending, ReachingTarget, Holding, Paused, Completed, Cancelled, Faulted }
public enum CommandStatus { Pending, Sent, Uncertain, Accepted, Rejected, Expired, Closed }

public sealed record Controller(Guid Id, string Name, string Platform, string CapabilitiesJson,
    string FirmwareVersion, int ProtocolVersion, DateTimeOffset? LastSeenUtc = null, DateTimeOffset? ArchivedUtc = null, long Version = 0);

public sealed record DevicePolicy(Guid Id, Guid DeviceId, int RevisionNumber, LossMode LossMode,
    long LossTimeoutSeconds, long? ContinueMaxOfflineSeconds, DateTimeOffset CreatedUtc,
    DateTimeOffset? AcknowledgedUtc, Guid ConcurrencyToken);

public sealed record BrewBatch(Guid Id, Guid RecipeVersionId, string BatchName, DateTimeOffset CreatedUtc,
    BatchStatus Status = BatchStatus.Planned, string? BatchNumber = null, DateTimeOffset? BrewedUtc = null,
    long? ActualVolumeMl = null, decimal? ActualOriginalGravity = null, decimal? ActualFinalGravity = null,
    DateTimeOffset? PackagedUtc = null, string? Notes = null, long Version = 0);

public sealed record BatchMeasurement(Guid Id, Guid BatchId, DateTimeOffset RecordedUtc,
    MeasurementType Type, decimal Value, string Unit, string? Notes = null);

public sealed record ControllerJob(Guid Id, Guid BatchId, Guid DeviceId, Guid RecipeVersionId, Guid ProfileId,
    string ExecutionSnapshotJson, int DevicePolicyRevision, RequestedState RequestedState,
    ReportedState? ReportedState, DateTimeOffset CreatedUtc, Guid ConcurrencyToken,
    DateTimeOffset? AcceptedUtc = null, DateTimeOffset? StartedUtc = null, DateTimeOffset? FinishedUtc = null,
    string? TerminalReason = null);

public sealed record RunStage(Guid Id, Guid JobId, Guid RecipeVersionId, int Order, Guid SourceStepId,
    string SnapshotJson, StageStatus Status = StageStatus.Pending, DateTimeOffset? StartedUtc = null,
    DateTimeOffset? CompletedUtc = null, long AccumulatedHoldSeconds = 0);

public sealed record ActiveDeviceJob(Guid DeviceId, Guid JobId, Guid BatchId);

public sealed record ControllerReading(Guid Id, Guid DeviceId, Guid BootId, long Sequence,
    DateTimeOffset SampledUtc, DateTimeOffset ReceivedUtc, decimal? LiquidC, decimal? AmbientC,
    decimal? TargetC, decimal HeatingOutput, decimal CoolingOutput, Guid? JobId, Guid? StageId, long FaultFlags);

public sealed record JobEvent(Guid Id, Guid JobId, Guid DeviceId, Guid BootId, long EventSequence,
    string EventType, DateTimeOffset OccurredUtc, DateTimeOffset ReceivedUtc, string PayloadJson);

public sealed record OutboxCommand(Guid CommandId, Guid DeviceId, Guid? JobId, string Type, string PayloadJson,
    DateTimeOffset CreatedUtc, DateTimeOffset ExpiresUtc, DateTimeOffset? LastAttemptUtc = null,
    int Attempts = 0, CommandStatus Status = CommandStatus.Pending, DateTimeOffset? AcknowledgedUtc = null,
    string? RejectionReason = null);
