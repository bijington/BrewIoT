using System.Text;
using System.Text.Json;
using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Recipes;
using Microsoft.EntityFrameworkCore;
using Wire = BrewIoT.Device.Contracts.V1;

namespace BrewIoT.Server.Data.Runs;

public sealed class ControllerUnavailableException() : InvalidOperationException("Controller unavailable or leased.");
public sealed class BatchUnavailableException() : InvalidOperationException("Batch unavailable or leased.");

public sealed class RunStore(IDbContextFactory<BrewContext> factory, TimeProvider clock)
{
    public async Task<DevicePolicy> RegisterAsync(Controller device, CancellationToken ct = default)
    {
        if (device.ArchivedUtc != null || device.ProtocolVersion <= 0)
            throw new ArgumentException("Invalid controller.");
        using var capabilities = JsonDocument.Parse(device.CapabilitiesJson);
        if (capabilities.RootElement.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Expected controller capabilities.");

        await using var db = await factory.CreateDbContextAsync(ct);
        var policy = new DevicePolicy(Guid.NewGuid(), device.Id, 1, LossMode.Pause, 30, null,
            clock.GetUtcNow(), null, Guid.NewGuid());
        db.Add(device);
        db.Add(policy);
        await db.SaveRunAsync(ct);
        return policy;
    }

    // Take a write lock before checking the lease or policy. Use the same lock order for
    // every writer (device, then batch) on both SQLite and PostgreSQL.
    static async Task LockIdleDevice(BrewContext db, Guid id, CancellationToken ct)
    {
        var found = await db.Set<Controller>().Where(d => d.Id == id && d.ArchivedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.LastSeenUtc, d => d.LastSeenUtc), ct);
        if (found != 1 || await db.Set<ActiveDeviceJob>().AnyAsync(l => l.DeviceId == id, ct))
            throw new ControllerUnavailableException();
    }

    static async Task<BrewBatch> LockBatch(BrewContext db, Guid id, CancellationToken ct)
    {
        var found = await db.Set<BrewBatch>().Where(b => b.Id == id && b.Status != BatchStatus.Archived)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.Status, b => b.Status), ct);
        if (found != 1 || await db.Set<ActiveDeviceJob>().AnyAsync(l => l.BatchId == id, ct))
            throw new BatchUnavailableException();
        return await db.Set<BrewBatch>().SingleAsync(b => b.Id == id, ct);
    }

    static Task<DevicePolicy> Latest(BrewContext db, Guid deviceId, CancellationToken ct) =>
        db.Set<DevicePolicy>().Where(p => p.DeviceId == deviceId).OrderByDescending(p => p.RevisionNumber).FirstAsync(ct);

    public async Task<DevicePolicy> RequestPolicyAsync(Guid deviceId, Guid token, LossMode mode, long timeoutSeconds,
        long? maximumOfflineSeconds, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(mode) || !Wire.MqttWire.ValidPolicy(Code(mode), timeoutSeconds, maximumOfflineSeconds))
            throw new ArgumentException("Invalid network loss policy.");

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockIdleDevice(db, deviceId, ct);
        if (!await db.Set<Controller>().AnyAsync(d => d.Id == deviceId && d.ProtocolVersion == 1, ct))
            throw new ArgumentException("Policy configuration requires protocol 1.");
        var previous = await Latest(db, deviceId, ct);
        if (previous.ConcurrencyToken != token) throw new DbUpdateConcurrencyException("Stale policy.");
        var policy = new DevicePolicy(Guid.NewGuid(), deviceId, checked(previous.RevisionNumber + 1),
            mode, timeoutSeconds, maximumOfflineSeconds, clock.GetUtcNow(), null, Guid.NewGuid());
        db.Add(policy);
        await db.SaveRunAsync(ct);
        await tx.CommitAsync(ct);
        return policy;
    }

    public async Task<DevicePolicy> AcknowledgePolicyAsync(Guid deviceId, int revision, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var policy = await db.Set<DevicePolicy>().SingleAsync(p => p.DeviceId == deviceId && p.RevisionNumber == revision, ct);
        if (policy.AcknowledgedUtc != null) return policy;
        var applied = policy with { AcknowledgedUtc = clock.GetUtcNow(), ConcurrencyToken = Guid.NewGuid() };
        db.Entry(policy).CurrentValues.SetValues(applied);
        await db.SaveRunAsync(ct);
        return applied;
    }

    public async Task CreateBatchAsync(BrewBatch batch, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (batch.Status != BatchStatus.Planned || batch.ActualVolumeMl <= 0 ||
            batch.ActualOriginalGravity <= 0 || batch.ActualFinalGravity <= 0 ||
            !await db.Set<RecipeVersion>().AnyAsync(v => v.Id == batch.RecipeVersionId && v.Status == RevisionStatus.Published
                && db.Set<BeerRecipe>().Any(r => r.Id == v.RecipeId && r.ArchivedUtc == null), ct))
            throw new ArgumentException("Expected a planned batch of a published revision.");
        db.Add(batch);
        await db.SaveRunAsync(ct);
    }

    public async Task<Controller> RenameDeviceAsync(Guid id, long version, string name, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockIdleDevice(db, id, ct);
        var device = await db.Set<Controller>().SingleAsync(d => d.Id == id, ct);
        if (device.Version != version) throw new DbUpdateConcurrencyException();
        var updated = device with { Name = name, Version = version + 1 };
        db.Entry(device).CurrentValues.SetValues(updated);
        await db.SaveRunAsync(ct);
        await tx.CommitAsync(ct);
        return updated;
    }

    public async Task<BrewBatch> EditBatchAsync(Guid id, long version, string name, string? number, string? notes, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var batch = await LockBatch(db, id, ct);
        if (batch.Version != version) throw new DbUpdateConcurrencyException();
        var updated = batch with { BatchName = name, BatchNumber = number, Notes = notes, Version = version + 1 };
        db.Entry(batch).CurrentValues.SetValues(updated);
        await db.SaveRunAsync(ct);
        await tx.CommitAsync(ct);
        return updated;
    }

    public async Task ArchiveDeviceAsync(Guid deviceId, CancellationToken ct = default, long? version = null)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockIdleDevice(db, deviceId, ct);
        var now = clock.GetUtcNow();
        var device = await db.Set<Controller>().SingleAsync(d => d.Id == deviceId, ct);
        if (version.HasValue && device.Version != version) throw new DbUpdateConcurrencyException();
        db.Entry(device).CurrentValues.SetValues(device with { ArchivedUtc = now, Version = device.Version + 1 });
        await db.SaveRunAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ArchiveBatchAsync(Guid batchId, CancellationToken ct = default, long? version = null)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var batch = await LockBatch(db, batchId, ct);
        if (version.HasValue && batch.Version != version) throw new DbUpdateConcurrencyException();
        db.Entry(batch).CurrentValues.SetValues(batch with { Status = BatchStatus.Archived, Version = batch.Version + 1 });
        await db.SaveRunAsync(ct);
        await tx.CommitAsync(ct);
    }

    static string Code<T>(T value) where T : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    static Wire.Capabilities ReadCapabilities(Controller device) =>
        ReportedCapabilities(device) ?? throw new ControllerUnavailableException();

    public static Wire.Capabilities? ReportedCapabilities(Controller device)
    {
        if (device.CapabilitiesJson == "{}") return null;
        try
        {
            return (Wire.Capabilities)Wire.MqttWire.ReadReport(Wire.Channel.Capabilities,
                Wire.Topics.For(device.Id, Wire.Channel.Capabilities), 1, false, Encoding.UTF8.GetBytes(device.CapabilitiesJson));
        }
        catch (JsonException) { return null; }
    }

    public async Task CheckProfileAsync(Guid id, FermentationProfile profile, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var device = await db.Set<Controller>().SingleOrDefaultAsync(d => d.Id == id && d.ArchivedUtc == null &&
            d.ProtocolVersion == 1, ct) ?? throw new ControllerUnavailableException();
        ExecutionSteps(profile, ReadCapabilities(device));
    }

    static Wire.FermentationStep[] ExecutionSteps(FermentationProfile profile, Wire.Capabilities? caps)
    {
        RecipeRules.Validate(profile);
        if (profile.Steps.Count == 0) throw new ArgumentException("Add at least one stage.");
        var steps = profile.Steps.Select(s => new Wire.FermentationStep(s.Order, s.Name, Code(s.Phase),
            s.TargetC, s.ToleranceC, Code(s.ControlMode), Code(s.TimingMode), s.DurationSeconds,
            s.StabilisationSeconds, s.ReachTimeoutSeconds, Guid.NewGuid())).ToArray();
        if (caps != null && steps.Any(step => step.TargetC <= caps.MinimumC || step.TargetC >= caps.MaximumC ||
            step.ControlMode != "cool" && !caps.CanHeat || step.ControlMode != "heat" && !caps.CanCool))
            throw new ArgumentException("The device cannot run every stage.");
        return steps;
    }

    public Task<ControllerJob> QueueStartAsync(Guid deviceId, Guid batchId, int installedRevision,
        Guid commandId, DateTimeOffset expiresUtc, CancellationToken ct = default) =>
        QueueAsync(deviceId, batchId, installedRevision, commandId, expiresUtc, null, default, ct);

    internal async Task<ControllerJob> QueueAsync(Guid deviceId, Guid batchId, int? installedRevision,
        Guid commandId, DateTimeOffset expiresUtc, Guid? connection, TimeSpan timeout, CancellationToken ct,
        int? expectedPolicy = null, bool preflight = false)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockIdleDevice(db, deviceId, ct);
        var batch = await LockBatch(db, batchId, ct);
        var policy = await Latest(db, deviceId, ct);
        if (expectedPolicy.HasValue && policy.RevisionNumber != expectedPolicy)
            throw new ControllerUnavailableException();
        var device = await db.Set<Controller>().SingleAsync(d => d.Id == deviceId, ct);
        Wire.Capabilities? capabilities = null;
        if (installedRevision == null)
        {
            var state = await DispatchStore.LiveStateAsync(db, deviceId, connection, clock.GetUtcNow(), timeout, ct);
            if (state.Status is not ("idle" or "completed" or "cancelled") || state.FaultFlags != 0 ||
                state.PolicyRevision != policy.RevisionNumber || policy.AcknowledgedUtc == null || device.ProtocolVersion != 1)
                throw new ControllerUnavailableException();
            installedRevision = state.PolicyRevision;
            capabilities = ReadCapabilities(device);
        }
        if (batch.Status == BatchStatus.Completed) throw new BatchUnavailableException();
        if (policy.RevisionNumber != installedRevision ||
            policy.AcknowledgedUtc == null || device.ProtocolVersion != 1)
            throw new InvalidOperationException("Batch, protocol or policy is not ready.");

        var version = await db.Set<RecipeVersion>().Include(v => v.Profile).ThenInclude(p => p!.Steps.OrderBy(s => s.Order))
            .SingleAsync(v => v.Id == batch.RecipeVersionId && v.Status == RevisionStatus.Published, ct);
        if (version.Profile is not { Steps.Count: > 0 } profile)
            throw new InvalidOperationException("Missing fermentation steps.");

        var now = clock.GetUtcNow();
        var id = Guid.NewGuid();
        var steps = ExecutionSteps(profile, capabilities);
        var command = new Wire.StartJobCommand(1, "startJob", commandId, deviceId, id, batchId, version.Id,
            profile.Id, policy.RevisionNumber, now, expiresUtc, steps);
        string payload;
        try { payload = Encoding.UTF8.GetString(Wire.StartJobWire.Encode(command)); }
        catch (JsonException ex) when (capabilities != null)
        {
            throw new ArgumentException("Profile exceeds the device command limits.", ex);
        }
        var job = new ControllerJob(id, batchId, deviceId, version.Id, profile.Id, payload, policy.RevisionNumber,
            RequestedState.DispatchPending, null, now, Guid.NewGuid());
        // Disposing the transaction rolls back the lock updates. Never enqueue a preview.
        if (preflight) return job;
        db.Add(job);
        using var snapshot = JsonDocument.Parse(payload);
        foreach (var step in profile.Steps)
            db.Add(new RunStage(steps[step.Order - 1].StageId!.Value, id, version.Id, step.Order, step.Id,
                snapshot.RootElement.GetProperty("steps")[step.Order - 1].GetRawText()));
        db.Add(new ActiveDeviceJob(deviceId, id, batchId));
        db.Add(new OutboxCommand(commandId, deviceId, id, command.Type, payload, now, expiresUtc));
        await db.SaveRunAsync(ct);
        await tx.CommitAsync(ct);
        return job;
    }

    public async Task MarkUncertainAsync(Guid jobId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var job = await db.Set<ControllerJob>().SingleAsync(j => j.Id == jobId &&
            j.RequestedState == RequestedState.DispatchPending, ct);
        var command = await db.Set<OutboxCommand>().SingleAsync(c => c.JobId == jobId && c.Type == "startJob", ct);
        db.Entry(job).CurrentValues.SetValues(job with
        {
            RequestedState = RequestedState.DispatchUncertain, ConcurrencyToken = Guid.NewGuid()
        });
        db.Entry(command).Property(c => c.Status).CurrentValue = CommandStatus.Uncertain;
        await db.SaveRunAsync(ct);
    }

    // Only call after reconciling an authenticated terminal report for this exact lease.
    public async Task RecordTerminalAsync(JobEvent report, ReportedState state, string? reason, CancellationToken ct = default)
    {
        if (state is not (ReportedState.Completed or ReportedState.Cancelled or ReportedState.Faulted)
            || report.EventType != Code(state))
            throw new ArgumentException("Expected a matching terminal report.");
        await using var db = await factory.CreateDbContextAsync(ct);
        var lease = await db.Set<ActiveDeviceJob>().SingleAsync(l => l.JobId == report.JobId && l.DeviceId == report.DeviceId, ct);
        var job = await db.Set<ControllerJob>().SingleAsync(j => j.Id == lease.JobId, ct);
        var command = await db.Set<OutboxCommand>().SingleAsync(c => c.JobId == job.Id && c.Type == "startJob", ct);
        db.Entry(job).CurrentValues.SetValues(job with
        {
            RequestedState = RequestedState.Closed, ReportedState = state, FinishedUtc = report.OccurredUtc,
            TerminalReason = reason, ConcurrencyToken = Guid.NewGuid()
        });
        db.Entry(command).CurrentValues.SetValues(command with
        {
            Status = command.AcknowledgedUtc == null ? CommandStatus.Closed : command.Status
        });
        db.Add(report);
        db.Remove(lease);
        await db.SaveRunAsync(ct);
    }

    public async Task AddMeasurementAsync(BatchMeasurement measurement, CancellationToken ct = default)
    {
        var valid = measurement.Type switch
        {
            MeasurementType.Gravity => measurement.Unit == "sg" && measurement.Value > 0,
            MeasurementType.Ph => measurement.Unit == "pH" && measurement.Value is >= 0 and <= 14,
            MeasurementType.Temperature => measurement.Unit == "C" && measurement.Value >= -273.15m,
            MeasurementType.Volume => measurement.Unit == "mL" && measurement.Value > 0,
            MeasurementType.Other => !string.IsNullOrWhiteSpace(measurement.Unit),
            _ => false
        };
        if (!valid) throw new ArgumentException("Invalid measurement value or unit.");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await db.Set<BrewBatch>().AnyAsync(b => b.Id == measurement.BatchId && b.Status != BatchStatus.Archived, ct))
            throw new InvalidOperationException("Batch unavailable.");
        db.Add(measurement);
        await db.SaveRunAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task AppendHistoryAsync(ControllerReading? reading, JobEvent? jobEvent, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (reading != null) db.Add(reading);
        if (jobEvent != null) db.Add(jobEvent);
        await db.SaveRunAsync(ct);
    }
}
