using System;

namespace BrewIoT.Shared.Models.V1;

public static class Monitoring
{
    public const string HubPath = "/api/v1/live";
    public const string Stream = "Watch";
}

public sealed record DeviceSnapshot(Guid DeviceId, bool Online, DateTimeOffset? LastSeenUtc,
    Guid? ActiveJobId, string? RequestedState, ReportDto? Report, SampleDto? Latest, RunProgress? Run = null);

public sealed record RunProgress(Guid JobId, string Batch, string? Stage, int? Order, long? DurationSeconds,
    decimal? TargetC, JobCommandDto? Command);

public sealed record ReportDto(Guid BootId, long Sequence, DateTimeOffset Timestamp, string Status,
    Guid? JobId, Guid? StageId, long AccumulatedHoldSeconds, long FaultFlags, int? PolicyRevision, string? StagePhase = null);

public sealed record SampleDto(Guid BootId, long Sequence, DateTimeOffset SampledUtc, Guid? JobId, Guid? StageId,
    decimal? LiquidC, decimal? AmbientC, decimal? TargetC, decimal HeatingOutput, decimal CoolingOutput, long FaultFlags);

public sealed record ReadingBucket(DateTimeOffset FromUtc, int Count, int LiquidCount, decimal? MinimumC,
    decimal? MeanC, decimal? MaximumC, decimal? MeanTargetC, bool HasFault);

public sealed record EventDto(Guid Id, Guid DeviceId, Guid JobId, Guid BootId, long Sequence,
    DateTimeOffset OccurredUtc, DateTimeOffset ReceivedUtc, string EventType, string? ReasonCode, Guid? StageId);

public sealed record RunSummary(Guid Id, string Batch, string Device, DateTimeOffset CreatedUtc, string State);
public sealed record HistorySettings(int RetentionDays, string? DashboardUrl);
