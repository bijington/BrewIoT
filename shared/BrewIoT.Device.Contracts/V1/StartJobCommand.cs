using System.Text.Json;
using System.Text.Json.Serialization;

namespace BrewIoT.Device.Contracts.V1;

public sealed record StartJobCommand(
    int SchemaVersion, string Type, Guid CommandId, Guid DeviceId, Guid JobId,
    Guid BatchId, Guid RecipeVersionId, Guid ProfileId, int DevicePolicyRevision,
    DateTimeOffset IssuedAtUtc, DateTimeOffset ExpiresAtUtc,
    IReadOnlyList<FermentationStep> Steps) : IDeviceCommand;

public sealed record FermentationStep(
    int Order, string Name, string Phase, decimal TargetC, decimal ToleranceC,
    string ControlMode, string TimingMode, long DurationSeconds,
    long StabilisationSeconds, long? ReachTimeoutSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? StageId = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 8,
    AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true, Converters = new[] { typeof(UtcInstantConverter), typeof(CelsiusConverter) })]
[JsonSerializable(typeof(StartJobCommand))]
internal partial class CommandJson : JsonSerializerContext;

public static class StartJobWire
{
    public const int MaxBytes = 32 * 1024;
    public const int MaxSteps = 32;

    public static byte[] Encode(StartJobCommand command)
    {
        Validate(command);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(command, CommandJson.Default.StartJobCommand);
        CheckLength(bytes.Length);
        return bytes;
    }

    public static StartJobCommand Decode(ReadOnlySpan<byte> utf8)
    {
        CheckLength(utf8.Length);
        var command = JsonSerializer.Deserialize(utf8, CommandJson.Default.StartJobCommand)
            ?? throw new JsonException("Missing command.");
        Validate(command);
        return command with { Steps = Array.AsReadOnly(command.Steps.ToArray()) };
    }

    private static void CheckLength(int length)
    {
        if (length is 0 or > MaxBytes)
            throw new JsonException("Invalid command size.");
    }

    private static void Validate(StartJobCommand command)
    {
        if (command.SchemaVersion != 1 || command.Type != "startJob")
            throw new JsonException("Unsupported command version or type.");

        if (command.CommandId == Guid.Empty || command.DeviceId == Guid.Empty ||
            command.JobId == Guid.Empty || command.BatchId == Guid.Empty ||
            command.RecipeVersionId == Guid.Empty || command.ProfileId == Guid.Empty ||
            command.DevicePolicyRevision < 1 || command.ExpiresAtUtc <= command.IssuedAtUtc)
            throw new JsonException("Invalid identifiers, policy revision or expiry.");

        if (command.Steps is null || command.Steps.Count is < 1 or > MaxSteps)
            throw new JsonException("Invalid step count.");

        var stages = new HashSet<Guid>();
        for (int i = 0; i < command.Steps.Count; i++)
        {
            var step = command.Steps[i];
            if (step is null || step.StageId is Guid id && (id == Guid.Empty || !stages.Add(id)) ||
                step.Order != i + 1 || string.IsNullOrWhiteSpace(step.Name) ||
                step.Name.Length > 200 || step.Name != step.Name.Trim() ||
                step.Phase is not ("fermentation" or "conditioning" or "coldCrash") ||
                step.ControlMode is not ("heat" or "cool" or "auto") ||
                step.TimingMode is not ("fromTarget" or "fromStageStart") ||
                step.ToleranceC <= 0 || step.DurationSeconds <= 0 ||
                step.StabilisationSeconds < 0 || step.ReachTimeoutSeconds is <= 0)
                throw new JsonException($"Invalid fermentation step at index {i}.");
        }
    }
}
