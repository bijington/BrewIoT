using BrewIoT.Shared.Models.Http.V1;
using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BrewIoT.Shared.Models.V1;

public sealed record VersionDto(Guid Id, Guid RecipeId, int RevisionNumber, string Status,
    DateTimeOffset CreatedUtc, DateTimeOffset? PublishedUtc, Guid ConcurrencyToken, RecipeContent Content);
public sealed record VersionSummary(Guid Id, Guid RecipeId, int RevisionNumber, string Status,
    string Name, Guid ConcurrencyToken, DateTimeOffset? ArchivedUtc);
public sealed record RevisionRequest(Guid ConcurrencyToken);
public sealed record MetadataEdit(Guid ConcurrencyToken, string Name, string? Description, string? Notes);
public sealed record DraftEdit(Guid ConcurrencyToken, string Name, string? Description, string? Notes,
    FermentationProfileDto Profile);
public sealed record ProfileEdit(Guid ConcurrencyToken, FermentationProfileDto? Profile);
public sealed record CopyRequest(Guid ConcurrencyToken, string Name);
public sealed record BatchCreate(Guid RecipeVersionId, string BatchName, string? BatchNumber = null, string? Notes = null);
public sealed record BatchEdit(long Version, string BatchName, string? BatchNumber, string? Notes);
public sealed record BatchDto(Guid Id, Guid RecipeVersionId, string BatchName, string? BatchNumber,
    string? Notes, string Status, DateTimeOffset CreatedUtc, long Version);
public sealed record DeviceAvailabilityDto(Guid DeviceId, bool Online, DateTimeOffset? LastSeenUtc);
public sealed record DeviceCreate(string Name, string Platform, string FirmwareVersion, int ProtocolVersion);
public sealed record DeviceEdit(long Version, string Name);
public sealed record DeviceDto(Guid Id, string Name, string Platform, string FirmwareVersion, int ProtocolVersion,
    DateTimeOffset? LastSeenUtc, DateTimeOffset? ArchivedUtc, long Version, CapabilityDto? Capabilities);
public sealed record CapabilityDto(bool CanHeat, bool CanCool, decimal MinimumC, decimal MaximumC,
    string Platform, string FirmwareVersion);
public sealed record PolicyEdit(Guid ConcurrencyToken, string LossMode, long LossTimeoutSeconds, long? ContinueMaxOfflineSeconds);
public sealed record PolicyDto(Guid DeviceId, int RevisionNumber, string LossMode, long LossTimeoutSeconds,
    long? ContinueMaxOfflineSeconds, int? LastAcknowledgedRevision, DateTimeOffset? AcknowledgedUtc, Guid ConcurrencyToken,
    string? CommandStatus);
public sealed record JobDto(Guid Id, Guid BatchId, Guid RecipeVersionId, Guid DeviceId, int PolicyRevision,
    string RequestedState, string? ReportedState, DateTimeOffset CreatedUtc, DateTimeOffset? AcceptedUtc,
    DateTimeOffset? StartedUtc, DateTimeOffset? FinishedUtc, string? TerminalReason,
    JobStageDto[] Stages, JobCommandDto? LatestCommand);
public sealed record JobStageDto(Guid Id, int Order, Guid SourceStepId, string Status,
    DateTimeOffset? StartedUtc, DateTimeOffset? CompletedUtc, long AccumulatedHoldSeconds);
public sealed record JobCommandDto(Guid CommandId, string Type, string Status, DateTimeOffset? AcknowledgedUtc,
    string? RejectionReason);
public sealed record SessionDto(bool CanOperate);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(VersionDto))]
[JsonSerializable(typeof(VersionSummary[]))]
[JsonSerializable(typeof(RecipeContent))]
[JsonSerializable(typeof(RevisionRequest))]
[JsonSerializable(typeof(MetadataEdit))]
[JsonSerializable(typeof(ProfileEdit))]
[JsonSerializable(typeof(DraftEdit))]
[JsonSerializable(typeof(FermentationProfileDto))]
[JsonSerializable(typeof(CopyRequest))]
[JsonSerializable(typeof(BatchCreate))]
[JsonSerializable(typeof(BatchEdit))]
[JsonSerializable(typeof(BatchDto))]
[JsonSerializable(typeof(BatchDto[]))]
[JsonSerializable(typeof(DeviceCreate))]
[JsonSerializable(typeof(DeviceEdit))]
[JsonSerializable(typeof(DeviceAvailabilityDto))]
[JsonSerializable(typeof(DeviceDto))]
[JsonSerializable(typeof(DeviceDto[]))]
[JsonSerializable(typeof(PolicyEdit))]
[JsonSerializable(typeof(PolicyDto))]
[JsonSerializable(typeof(StartJobRequest))]
[JsonSerializable(typeof(JobDto))]
[JsonSerializable(typeof(SessionDto))]
[JsonSerializable(typeof(DeviceSnapshot))]
[JsonSerializable(typeof(SampleDto[]))]
[JsonSerializable(typeof(ReadingBucket[]))]
[JsonSerializable(typeof(RunSummary[]))]
[JsonSerializable(typeof(HistorySettings))]
[JsonSerializable(typeof(EventDto[]))]
public partial class OperatorJson : JsonSerializerContext;
