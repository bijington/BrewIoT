using BrewIoT.Shared.Models.Http.V1;
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace BrewIoT.Shared.Models.V1;

// Each host supplies the base address and credential handler. Never put credentials in URLs.
public sealed class OperatorClient(HttpClient http)
{
    static OperatorJson Json => OperatorJson.Default;

    public async Task<bool> IsAliveAsync(CancellationToken ct)
    {
        using var response = await http.GetAsync("alive", ct);
        return response.IsSuccessStatusCode;
    }

    public Task<SessionDto> SessionAsync(CancellationToken ct = default) => Get("session", Json.SessionDto, ct);

    public Task<VersionSummary[]> RecipesAsync(int offset = 0, int limit = 25, CancellationToken ct = default) =>
        Get($"recipes?offset={offset}&limit={limit}", Json.VersionSummaryArray, ct);

    public Task<VersionSummary[]> SearchAsync(string search, int offset = 0, CancellationToken ct = default) =>
        Get($"recipes?allVersions=true&search={Uri.EscapeDataString(search.Trim())}&offset={offset}&limit=20",
            Json.VersionSummaryArray, ct);

    public Task<RevisionRequest> SaveDraftAsync(Guid id, DraftEdit edit, CancellationToken ct = default) =>
        Send(HttpMethod.Put, $"versions/{id}/draft", edit, Json.DraftEdit, Json.RevisionRequest, ct);

    public Task CheckProfileAsync(Guid device, FermentationProfileDto profile, CancellationToken ct = default) =>
        SendEmpty(HttpMethod.Post, $"devices/{device}/check-profile", JsonContent.Create(profile, Json.FermentationProfileDto), ct);

    public Task<BatchDto[]> LinkedBatchesAsync(Guid version, int offset = 0, CancellationToken ct = default) =>
        Get($"batches?recipeVersionId={version}&offset={offset}&limit=20", Json.BatchDtoArray, ct);

    public Task<VersionSummary[]> VersionsAsync(Guid recipeId, int offset = 0, int limit = 25, CancellationToken ct = default) =>
        Get($"recipes/{recipeId}/versions?offset={offset}&limit={limit}", Json.VersionSummaryArray, ct);

    public Task<VersionDto> VersionAsync(Guid id, CancellationToken ct = default) =>
        Get($"versions/{id}", Json.VersionDto, ct);

    public Task<VersionDto> CreateAsync(RecipeContent content, CancellationToken ct = default) =>
        Send(HttpMethod.Post, "recipes", content, Json.RecipeContent, Json.VersionDto, ct);

    public Task<RevisionRequest> EditProfileAsync(Guid id, ProfileEdit edit, CancellationToken ct = default) =>
        Send(HttpMethod.Put, $"versions/{id}/profile", edit, Json.ProfileEdit, Json.RevisionRequest, ct);

    public Task<RevisionRequest> EditMetadataAsync(Guid id, MetadataEdit edit, CancellationToken ct = default) =>
        Send(HttpMethod.Put, $"versions/{id}/metadata", edit, Json.MetadataEdit, Json.RevisionRequest, ct);

    public Task<RevisionRequest> PublishAsync(Guid id, RevisionRequest input, CancellationToken ct = default) =>
        Send(HttpMethod.Post, $"versions/{id}/publish", input, Json.RevisionRequest, Json.RevisionRequest, ct);

    public Task<VersionDto> DraftAsync(Guid id, CopyRequest input, CancellationToken ct = default) =>
        Send(HttpMethod.Post, $"versions/{id}/draft", input, Json.CopyRequest, Json.VersionDto, ct);

    public Task<VersionDto> DuplicateAsync(Guid id, CopyRequest input, CancellationToken ct = default) =>
        Send(HttpMethod.Post, $"versions/{id}/duplicate", input, Json.CopyRequest, Json.VersionDto, ct);

    public Task ArchiveRecipeAsync(Guid id, RevisionRequest input, CancellationToken ct = default) =>
        SendEmpty(HttpMethod.Post, $"versions/{id}/archive", JsonContent.Create(input, Json.RevisionRequest), ct);

    public Task<BatchDto[]> BatchesAsync(int offset = 0, int limit = 25, CancellationToken ct = default) =>
        Get($"batches?offset={offset}&limit={limit}", Json.BatchDtoArray, ct);

    public Task<BatchDto> BatchAsync(Guid id, CancellationToken ct = default) => Get($"batches/{id}", Json.BatchDto, ct);

    public Task<BatchDto> CreateBatchAsync(BatchCreate input, CancellationToken ct = default) =>
        Send(HttpMethod.Post, "batches", input, Json.BatchCreate, Json.BatchDto, ct);

    public Task<BatchDto> EditBatchAsync(Guid id, BatchEdit input, CancellationToken ct = default) =>
        Send(HttpMethod.Put, $"batches/{id}", input, Json.BatchEdit, Json.BatchDto, ct);

    public Task ArchiveBatchAsync(Guid id, long version, CancellationToken ct = default) =>
        SendEmpty(HttpMethod.Delete, $"batches/{id}?version={version}", null, ct);

    public Task<DeviceDto[]> DevicesAsync(int offset = 0, int limit = 25, CancellationToken ct = default) =>
        Get($"devices?offset={offset}&limit={limit}", Json.DeviceDtoArray, ct);

    public Task<DeviceDto> DeviceAsync(Guid id, CancellationToken ct = default) => Get($"devices/{id}", Json.DeviceDto, ct);

    public Task<DeviceSnapshot> SnapshotAsync(Guid id, CancellationToken ct = default) =>
        Get($"devices/{id}/snapshot", Json.DeviceSnapshot, ct);

    static string Period(DateTimeOffset from, DateTimeOffset to) =>
        FormattableString.Invariant($"from={from.UtcDateTime:O}&to={to.UtcDateTime:O}");

    static string JobFilter(Guid? jobId) => jobId.HasValue ? $"&jobId={jobId}" : "";

    public Task<RunSummary[]> RunsAsync(int offset, CancellationToken ct) =>
        Get($"jobs?offset={offset}&limit=25", Json.RunSummaryArray, ct);

    public Task<HistorySettings> HistorySettingsAsync(CancellationToken ct) =>
        Get("history/settings", Json.HistorySettings, ct);

    public Task<SampleDto[]> ReadingsAsync(Guid id, DateTimeOffset from, DateTimeOffset to,
        int offset = 0, int limit = 25, Guid? jobId = null, CancellationToken ct = default) =>
        Get($"devices/{id}/readings?{Period(from, to)}&offset={offset}&limit={limit}{JobFilter(jobId)}", Json.SampleDtoArray, ct);

    public Task<ReadingBucket[]> BucketsAsync(Guid id, DateTimeOffset from, DateTimeOffset to,
        int minutes, Guid? jobId = null, CancellationToken ct = default) =>
        Get($"devices/{id}/buckets?{Period(from, to)}&minutes={minutes}{JobFilter(jobId)}", Json.ReadingBucketArray, ct);

    public Task<EventDto[]> EventsAsync(Guid jobId, int offset = 0, int limit = 25, CancellationToken ct = default) =>
        Get($"jobs/{jobId}/events?offset={offset}&limit={limit}", Json.EventDtoArray, ct);

    public Task<DeviceDto> RegisterAsync(DeviceCreate input, CancellationToken ct = default) =>
        Send(HttpMethod.Post, "devices", input, Json.DeviceCreate, Json.DeviceDto, ct);

    public Task<DeviceDto> RenameAsync(Guid id, DeviceEdit input, CancellationToken ct = default) =>
        Send(HttpMethod.Put, $"devices/{id}", input, Json.DeviceEdit, Json.DeviceDto, ct);

    public Task ArchiveDeviceAsync(Guid id, long version, CancellationToken ct = default) =>
        SendEmpty(HttpMethod.Delete, $"devices/{id}?version={version}", null, ct);

    public Task<PolicyDto> PolicyAsync(Guid id, CancellationToken ct = default) =>
        Get($"devices/{id}/policy", Json.PolicyDto, ct);

    public Task<PolicyDto> RequestPolicyAsync(Guid id, PolicyEdit input, CancellationToken ct = default) =>
        Send(HttpMethod.Put, $"devices/{id}/policy", input, Json.PolicyEdit, Json.PolicyDto, ct);

    public Task PreflightAsync(StartJobRequest input, int expectedPolicy, CancellationToken ct) =>
        SendEmpty(HttpMethod.Post, $"jobs/preflight?expectedPolicy={expectedPolicy}",
            JsonContent.Create(input, Json.StartJobRequest), ct);

    public Task<JobDto> StartAsync(StartJobRequest input, int expectedPolicy, CancellationToken ct) =>
        Send(HttpMethod.Post, $"jobs?expectedPolicy={expectedPolicy}", input, Json.StartJobRequest, Json.JobDto, ct);

    public Task<JobDto> JobAsync(Guid id, CancellationToken ct = default) => Get($"jobs/{id}", Json.JobDto, ct);

    public Task PauseAsync(Guid id, CancellationToken ct = default) =>
        SendEmpty(HttpMethod.Post, $"jobs/{id}/pause", null, ct);

    public Task ResumeAsync(Guid id, CancellationToken ct = default) =>
        SendEmpty(HttpMethod.Post, $"jobs/{id}/resume", null, ct);

    public Task CancelAsync(Guid id, CancellationToken ct = default) =>
        SendEmpty(HttpMethod.Post, $"jobs/{id}/cancel", null, ct);

    public Task ResetFaultAsync(Guid id, CancellationToken ct = default) =>
        SendEmpty(HttpMethod.Post, $"jobs/{id}/reset-fault", null, ct);

    async Task<T> Get<T>(string path, JsonTypeInfo<T> type, CancellationToken ct) =>
        await http.GetFromJsonAsync("api/v1/" + path, type, ct) ?? throw new JsonException("Empty response.");

    async Task<T> Send<TInput, T>(HttpMethod method, string path, TInput data, JsonTypeInfo<TInput> input,
        JsonTypeInfo<T> output, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, "api/v1/" + path) { Content = JsonContent.Create(data, input) };
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(output, ct) ?? throw new JsonException("Empty response.");
    }

    async Task SendEmpty(HttpMethod method, string path, HttpContent? data, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, "api/v1/" + path) { Content = data };
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }
}
