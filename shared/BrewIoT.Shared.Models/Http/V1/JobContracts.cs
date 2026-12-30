using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BrewIoT.Shared.Models.Http.V1;

// The API derives the published revision, profile and applied policy from these IDs.
public sealed class StartJobRequest(Guid deviceId, Guid batchId)
{
    public Guid DeviceId { get; } = JobJson.RequireId(deviceId);
    public Guid BatchId { get; } = JobJson.RequireId(batchId);
}

// A 202 receipt identifies the durable request only.
public sealed class JobReceipt(Guid jobId, Guid commandId)
{
    public Guid JobId { get; } = JobJson.RequireId(jobId);
    public Guid CommandId { get; } = JobJson.RequireId(commandId);
}

public sealed class ApiError(string code, string message, string? field = null)
{
    public string Code { get; } = !string.IsNullOrWhiteSpace(code) && code.Length <= 64
        ? code : throw new JsonException("Invalid error code.");
    public string Message { get; } = !string.IsNullOrWhiteSpace(message) && message.Length <= 500
        ? message : throw new JsonException("Invalid error message.");
    public string? Field { get; } = field?.Length > 200 ? throw new JsonException("Invalid field.") : field;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(StartJobRequest))]
[JsonSerializable(typeof(JobReceipt))]
[JsonSerializable(typeof(ApiError))]
public partial class JobJson : JsonSerializerContext
{
    public const string JobsPath = "/api/v1/jobs";

    internal static Guid RequireId(Guid id) =>
        id != System.Guid.Empty ? id : throw new JsonException("Expected a non-empty UUID.");

    public static StartJobRequest ReadStart(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length > 1024)
            throw new JsonException("Start request exceeds 1 KiB.");

        return JsonSerializer.Deserialize(utf8, Default.StartJobRequest)
            ?? throw new JsonException("Missing start request.");
    }
}
