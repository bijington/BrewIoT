using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Data.Runs;
using BrewIoT.Shared.Models.V1;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.ApiService.V1;

internal static partial class OperatorApi
{
    static void MapMonitoring(RouteGroupBuilder api)
    {
        api.MapGet("/jobs", async (int? offset, int? limit, BrewContext db, CancellationToken ct) =>
        {
            var rows = await (from j in db.Set<ControllerJob>()
                              join b in db.Set<BrewBatch>() on j.BatchId equals b.Id
                              join d in db.Set<Controller>() on j.DeviceId equals d.Id
                              orderby j.CreatedUtc descending, j.Id
                              select new { j.Id, b.BatchName, d.Name, j.CreatedUtc, j.ReportedState, j.RequestedState })
                .Page(offset, limit).ToArrayAsync(ct);
            return rows.Select(j => new RunSummary(j.Id, j.BatchName, j.Name, j.CreatedUtc,
                j.ReportedState is { } state ? RecipeMapper.Code(state) : RecipeMapper.Code(j.RequestedState))).ToArray();
        });

        api.MapGet("/history/settings", (HttpContext context, MonitoringSettings settings, IConfiguration config) =>
        {
            var dashboard = context.User.IsInRole("Operator") ? config["Diagnostics:DashboardUrl"] : null;
            return new HistorySettings((int)settings.Retention.TotalDays, RunHistory.Dashboard(dashboard)?.AbsoluteUri);
        });

        api.MapGet("/devices/{id:guid}/snapshot", async (Guid id, Snapshots snapshots, CancellationToken ct) =>
            await snapshots.ReadAsync(id, ct) ?? throw new KeyNotFoundException());

        api.MapGet("/devices/{id:guid}/readings", async (Guid id, DateTimeOffset from, DateTimeOffset to,
            Guid? jobId, int? offset, int? limit, BrewContext db, CancellationToken ct) =>
        {
            Range(from, to);
            if (to - from > TimeSpan.FromDays(1)) throw new ArgumentException("Use buckets for ranges over one day.");
            await RequireDevice(db, id, ct);
            return await db.Set<ControllerReading>().AsNoTracking()
                .Where(r => r.DeviceId == id && (jobId == null || r.JobId == jobId) && r.SampledUtc >= from && r.SampledUtc < to)
                .OrderBy(r => r.SampledUtc).ThenBy(r => r.Id).Page(offset, limit)
                .Select(r => Sample(r)).ToArrayAsync(ct);
        });

        api.MapGet("/devices/{id:guid}/buckets", async (Guid id, DateTimeOffset from, DateTimeOffset to,
            Guid? jobId, int minutes, BrewContext db, HistoryStore history, CancellationToken ct) =>
        {
            Range(from, to);
            await RequireDevice(db, id, ct);
            var buckets = await history.SummarizeAsync(id, from, to, minutes, ct, jobId);
            return buckets.Select(b => new ReadingBucket(b.Start, b.Count, b.LiquidCount,
                b.Minimum, b.Mean, b.Maximum, b.Target, b.HasFault)).ToArray();
        });

        api.MapGet("/jobs/{id:guid}/events", async (Guid id, int? offset, int? limit, BrewContext db, CancellationToken ct) =>
        {
            if (!await db.Set<ControllerJob>().AnyAsync(j => j.Id == id, ct)) throw new KeyNotFoundException();
            var events = await db.Set<JobEvent>().AsNoTracking().Where(e => e.JobId == id)
                .OrderBy(e => e.OccurredUtc).ThenBy(e => e.EventSequence).ThenBy(e => e.Id)
                .Page(offset, limit).ToArrayAsync(ct);
            return events.Select(e =>
            {
                using var payload = JsonDocument.Parse(e.PayloadJson);
                var root = payload.RootElement;
                return new EventDto(e.Id, e.DeviceId, e.JobId, e.BootId, e.EventSequence,
                    e.OccurredUtc, e.ReceivedUtc, e.EventType,
                    root.TryGetProperty("reasonCode", out var reason) ? reason.GetString() : null,
                    root.TryGetProperty("stageId", out var stage) && stage.ValueKind == JsonValueKind.String
                        ? stage.GetGuid() : null);
            }).ToArray();
        });
    }

    static void Range(DateTimeOffset from, DateTimeOffset to)
    {
        if (from.Offset != TimeSpan.Zero || to.Offset != TimeSpan.Zero || from >= to)
            throw new ArgumentException("Supply an increasing UTC range.");
    }

    static async Task RequireDevice(BrewContext db, Guid id, CancellationToken ct)
    {
        if (!await db.Set<Controller>().AnyAsync(d => d.Id == id, ct)) throw new KeyNotFoundException();
    }

    internal static SampleDto Sample(ControllerReading r) => new(r.BootId, r.Sequence, r.SampledUtc, r.JobId,
        r.StageId, r.LiquidC, r.AmbientC, r.TargetC, r.HeatingOutput, r.CoolingOutput, r.FaultFlags);
}

internal sealed class Snapshots(IDbContextFactory<BrewContext> factory, TimeProvider clock,
    MonitoringSettings settings, IServiceProvider services)
{
    public Guid? Connection => services.GetService<BrokerConnection>()?.Connection;

    public async Task<DeviceSnapshot?> ReadAsync(Guid id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await (from d in db.Set<Controller>().AsNoTracking()
                         where d.Id == id
                         join c in db.Set<DeviceContact>() on d.Id equals c.DeviceId into contacts
                         from contact in contacts.DefaultIfEmpty()
                         join l in db.Set<ActiveDeviceJob>() on d.Id equals l.DeviceId into leases
                         from lease in leases.DefaultIfEmpty()
                         join j in db.Set<ControllerJob>() on lease.JobId equals j.Id into jobs
                         from job in jobs.DefaultIfEmpty()
                         select new { d.ArchivedUtc, d.LastSeenUtc, contact, Job = (Guid?)job.Id,
                             Intent = (RequestedState?)job.RequestedState }).SingleOrDefaultAsync(ct);
        if (row == null) return null;
        var latest = await db.Set<ControllerReading>().AsNoTracking().Where(r => r.DeviceId == id)
            .OrderByDescending(r => r.SampledUtc).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        var online = row.ArchivedUtc == null && row.contact?.Online(Connection, now, settings.Timeout) == true;
        ReportDto? report = null;
        if (online && row.contact is { StateJson: string json, StateUtc: { } stamp } && now - stamp < settings.Timeout)
        {
            var state = (DeviceState)MqttWire.ReadReport(Channel.State, Topics.For(id, Channel.State), 1, false,
                Encoding.UTF8.GetBytes(json));
            report = new(state.BootId, state.Sequence, state.Timestamp, state.Status, state.JobId, state.StageId,
                state.AccumulatedHoldSeconds, state.FaultFlags, state.PolicyRevision, state.StagePhase);
        }
        RunProgress? progress = null;
        if ((row.Job ?? report?.JobId) is Guid jobId)
        {
            var batch = await (from job in db.Set<ControllerJob>()
                               join b in db.Set<BrewBatch>() on job.BatchId equals b.Id
                               where job.Id == jobId && job.DeviceId == id
                               select b.BatchName).SingleOrDefaultAsync(ct);
            if (batch != null)
            {
                var stageId = report?.JobId == jobId ? report.StageId : null;
                var stage = await (from s in db.Set<RunStage>()
                                   join step in db.Set<Recipes.FermentationStep>() on s.SourceStepId equals step.Id
                                   where s.JobId == jobId && s.Id == stageId
                                   select new { s.Order, step.Name, step.DurationSeconds, step.TargetC }).SingleOrDefaultAsync(ct);
                progress = new(jobId, batch, stage?.Name, stage?.Order, stage?.DurationSeconds, stage?.TargetC,
                    await OperatorApi.LatestCommand(db, jobId, ct));
            }
        }
        return new(id, online, row.LastSeenUtc, row.Job, row.Intent is { } intent ? RecipeMapper.Code(intent) : null, report,
            latest == null ? null : OperatorApi.Sample(latest), progress);
    }
}

// Each stream starts with a complete projection. Slow readers naturally coalesce intermediate changes.
internal sealed class MonitoringHub(Snapshots snapshots, TimeProvider clock) : Hub
{
    [HubMethodName(Monitoring.Stream)]
    public async IAsyncEnumerable<DeviceSnapshot> Watch(Guid id, [EnumeratorCancellation] CancellationToken ct)
    {
        DeviceSnapshot? last = null;
        var unchanged = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2), clock);
        do
        {
            var snapshot = await snapshots.ReadAsync(id, ct) ?? throw new HubException("Device unavailable.");
            // Periodically confirm unchanged/offline projections to distinguish a stalled stream.
            if (snapshot != last || ++unchanged >= 5)
            {
                unchanged = 0;
                yield return snapshot;
            }
            last = snapshot;
        } while (await timer.WaitForNextTickAsync(ct));
    }
}
