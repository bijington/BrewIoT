using BrewIoT.Shared.Models.Http.V1;
using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Data.Runs;
using BrewIoT.Server.Recipes;
using BrewIoT.Shared.Models.V1;
using Microsoft.EntityFrameworkCore;
using static BrewIoT.Server.ApiService.V1.RecipeMapper;

namespace BrewIoT.Server.ApiService.V1;

internal static partial class OperatorApi
{
    static void MapResources(RouteGroupBuilder api, RouteGroupBuilder write)
    {
        api.MapGet("/devices", async (BrewContext db, int? offset, int? limit, bool? includeArchived, CancellationToken ct) =>
            (await db.Set<Controller>().Where(d => includeArchived == true || d.ArchivedUtc == null)
                .OrderBy(d => d.Name).ThenBy(d => d.Id).Page(offset, limit).ToListAsync(ct)).Select(DeviceView));
        api.MapGet("/devices/{id:guid}", async (Guid id, BrewContext db, CancellationToken ct) =>
            DeviceView(await db.Set<Controller>().FindAsync([id], ct) ?? throw new KeyNotFoundException()));
        api.MapGet("/devices/{id:guid}/availability", async (Guid id, BrewContext db, DispatchStore store,
            IServiceProvider services, CancellationToken ct) =>
        {
            var device = await db.Set<Controller>().FindAsync([id], ct) ?? throw new KeyNotFoundException();
            var session = services.GetService<BrokerConnection>()?.Connection;
            return new DeviceAvailabilityDto(id, device.ArchivedUtc == null && await store.OnlineAsync(id, session, ct),
                device.LastSeenUtc);
        });
        write.MapPost("/devices", async (DeviceCreate input, RunStore store, CancellationToken ct) =>
        {
            var device = new Controller(Guid.NewGuid(), Label(input.Name), Label(input.Platform), "{}",
                Label(input.FirmwareVersion), input.ProtocolVersion);
            await store.RegisterAsync(device, ct);
            return Results.Created($"/api/v1/devices/{device.Id}", DeviceView(device));
        });
        write.MapPut("/devices/{id:guid}", async (Guid id, DeviceEdit edit, RunStore store, CancellationToken ct) =>
            DeviceView(await store.RenameDeviceAsync(id, edit.Version, Label(edit.Name), ct)));
        write.MapDelete("/devices/{id:guid}", async (Guid id, long version, RunStore store, CancellationToken ct) =>
        {
            await store.ArchiveDeviceAsync(id, ct, version);
            return Results.NoContent();
        });
        api.MapGet("/devices/{id:guid}/policy", Policy);
        write.MapPut("/devices/{id:guid}/policy", async (Guid id, PolicyEdit input, BrewContext db, RunStore store, CancellationToken ct) =>
        {
            await store.RequestPolicyAsync(id, input.ConcurrencyToken, Parse<LossMode>(input.LossMode),
                input.LossTimeoutSeconds, input.ContinueMaxOfflineSeconds, ct);
            return await Policy(id, db, ct);
        });

        api.MapGet("/batches", async (BrewContext db, Guid? recipeVersionId, int? offset, int? limit,
            bool? includeArchived, CancellationToken ct) =>
            (await db.Set<BrewBatch>().Where(b => (includeArchived == true || b.Status != BatchStatus.Archived) &&
                (recipeVersionId == null || b.RecipeVersionId == recipeVersionId))
                .OrderByDescending(b => b.CreatedUtc).ThenBy(b => b.Id).Page(offset, limit).ToListAsync(ct)).Select(BatchView));
        api.MapGet("/batches/{id:guid}", async (Guid id, BrewContext db, CancellationToken ct) =>
            BatchView(await db.Set<BrewBatch>().FindAsync([id], ct) ?? throw new KeyNotFoundException()));
        write.MapPost("/batches", async (BatchCreate input, RunStore store, TimeProvider clock, CancellationToken ct) =>
        {
            var batch = new BrewBatch(Guid.NewGuid(), input.RecipeVersionId, Label(input.BatchName), clock.GetUtcNow(),
                BatchNumber: input.BatchNumber, Notes: input.Notes);
            await store.CreateBatchAsync(batch, ct);
            return Results.Created($"/api/v1/batches/{batch.Id}", BatchView(batch));
        });
        write.MapPut("/batches/{id:guid}", async (Guid id, BatchEdit input, RunStore store, CancellationToken ct) =>
            BatchView(await store.EditBatchAsync(id, input.Version, Label(input.BatchName), input.BatchNumber, input.Notes, ct)));
        write.MapDelete("/batches/{id:guid}", async (Guid id, long version, RunStore store, CancellationToken ct) =>
        {
            await store.ArchiveBatchAsync(id, ct, version);
            return Results.NoContent();
        });
        write.MapPost("/jobs/preflight", async (StartJobRequest input, int expectedPolicy, BrewContext db, DispatchStore store,
            IServiceProvider services, CancellationToken ct) =>
        {
            await ValidateStart(input, db, ct);
            await store.StartAsync(input.DeviceId, input.BatchId, services.GetService<BrokerConnection>()?.Connection,
                ct, expectedPolicy, preflight: true);
            return Results.NoContent();
        });
        write.MapPost("/jobs", StartJob);
        api.MapGet("/jobs/{id:guid}", JobView);
        foreach (var (route, type) in new[] { ("pause", "pauseJob"), ("resume", "resumeJob"),
            ("cancel", "cancelJob"), ("reset-fault", "resetFault") })
        {
            write.MapPost("/jobs/{id:guid}/" + route, async (Guid id, BrewContext db, DispatchStore store,
                IServiceProvider services, CancellationToken ct) =>
            {
                var job = await db.Set<ControllerJob>().FindAsync([id], ct) ?? throw new KeyNotFoundException();
                await store.ControlAsync(job.DeviceId, id, type, services.GetService<BrokerConnection>()?.Connection, ct);
                return Results.Accepted($"/api/v1/jobs/{id}");
            });
        }
    }

    static string Label(string text) => text.Length is > 0 and <= 200 && text == text.Trim()
        ? text : throw new ArgumentException("Use a trimmed label of 1–200 characters.");

    static DeviceDto DeviceView(Controller d)
    {
        var caps = RunStore.ReportedCapabilities(d);
        return new(d.Id, d.Name, d.Platform, d.FirmwareVersion, d.ProtocolVersion, d.LastSeenUtc, d.ArchivedUtc,
            d.Version, caps == null ? null : new(caps.CanHeat, caps.CanCool, caps.MinimumC, caps.MaximumC,
                caps.Platform, caps.FirmwareVersion));
    }

    static BatchDto BatchView(BrewBatch b) =>
        new(b.Id, b.RecipeVersionId, b.BatchName, b.BatchNumber, b.Notes, Code(b.Status), b.CreatedUtc, b.Version);

    static async Task<PolicyDto> Policy(Guid id, BrewContext db, CancellationToken ct)
    {
        var policies = db.Set<DevicePolicy>().Where(p => p.DeviceId == id);
        var latest = await policies.OrderByDescending(p => p.RevisionNumber).FirstOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException();
        var acknowledged = await policies.Where(p => p.AcknowledgedUtc != null && p.RevisionNumber <= latest.RevisionNumber)
            .OrderByDescending(p => p.RevisionNumber).FirstOrDefaultAsync(ct);
        var status = await db.Set<OutboxCommand>()
            .Where(c => c.CommandId == latest.Id && c.DeviceId == id && c.Type == "configurePolicy")
            .Select(c => (CommandStatus?)c.Status).SingleOrDefaultAsync(ct);
        return new(id, latest.RevisionNumber, Code(latest.LossMode), latest.LossTimeoutSeconds,
            latest.ContinueMaxOfflineSeconds, acknowledged?.RevisionNumber, acknowledged?.AcknowledgedUtc, latest.ConcurrencyToken,
            status.HasValue ? Code(status.Value) : null);
    }

    static async Task<JobDto> JobView(Guid id, BrewContext db, CancellationToken ct)
    {
        var job = await db.Set<ControllerJob>().FindAsync([id], ct) ?? throw new KeyNotFoundException();
        var stages = await db.Set<RunStage>().Where(s => s.JobId == id).OrderBy(s => s.Order).ToListAsync(ct);
        var command = await LatestCommand(db, id, ct);
        var reason = job.TerminalReason;
        if (reason == null && job.ReportedState is ReportedState.Faulted or ReportedState.Cancelled)
        {
            var type = Code(job.ReportedState.Value);
            var json = await db.Set<JobEvent>().Where(e => e.JobId == id && e.EventType == type)
                .OrderByDescending(e => e.OccurredUtc).Select(e => e.PayloadJson).FirstOrDefaultAsync(ct);
            if (json != null)
            {
                using var payload = System.Text.Json.JsonDocument.Parse(json);
                if (payload.RootElement.TryGetProperty("reasonCode", out var code)) reason = code.GetString();
            }
            if (reason == null && job.ReportedState == ReportedState.Cancelled &&
                await db.Set<OutboxCommand>().AnyAsync(c => c.JobId == id && c.Type == "cancelJob" && c.Status == CommandStatus.Accepted, ct))
                reason = "operatorCancellation";
        }
        return new(job.Id, job.BatchId, job.RecipeVersionId, job.DeviceId, job.DevicePolicyRevision,
            Code(job.RequestedState), job.ReportedState is { } reported ? Code(reported) : null,
            job.CreatedUtc, job.AcceptedUtc, job.StartedUtc, job.FinishedUtc, reason,
            stages.Select(s => new JobStageDto(s.Id, s.Order, s.SourceStepId, Code(s.Status),
                s.StartedUtc, s.CompletedUtc, s.AccumulatedHoldSeconds)).ToArray(),
            command);
    }

    internal static async Task<JobCommandDto?> LatestCommand(BrewContext db, Guid id, CancellationToken ct)
    {
        var command = await db.Set<OutboxCommand>().Where(c => c.JobId == id)
            .OrderByDescending(c => c.CreatedUtc).ThenByDescending(c => c.CommandId)
            .Select(c => new { c.CommandId, c.Type, c.Status, c.AcknowledgedUtc, c.RejectionReason })
            .FirstOrDefaultAsync(ct);
        return command == null ? null : new(command.CommandId, command.Type, Code(command.Status),
            command.AcknowledgedUtc, command.RejectionReason);
    }

    static async Task ValidateStart(StartJobRequest input, BrewContext db, CancellationToken ct)
    {
        var batch = await db.Set<BrewBatch>().FindAsync([input.BatchId], ct);
        if (batch == null || batch.Status is BatchStatus.Archived or BatchStatus.Completed ||
            !await db.Set<RecipeVersion>().AnyAsync(v => v.Id == batch.RecipeVersionId &&
                v.Status == RevisionStatus.Published && v.Profile != null && v.Profile.Steps.Any(), ct))
            throw new ArgumentException("Select an open batch with a published fermentation profile.");
        if (!await db.Set<Controller>().AnyAsync(d => d.Id == input.DeviceId && d.ArchivedUtc == null, ct))
            throw new ArgumentException("Select a registered device.");
    }

    static async Task<IResult> StartJob(StartJobRequest input, int? expectedPolicy, BrewContext db, DispatchStore store,
        IServiceProvider services, CancellationToken ct)
    {
        await ValidateStart(input, db, ct);
        var job = await store.StartAsync(input.DeviceId, input.BatchId, services.GetService<BrokerConnection>()?.Connection, ct, expectedPolicy);
        return Results.Accepted($"/api/v1/jobs/{job.Id}", await JobView(job.Id, db, ct));
    }
}
