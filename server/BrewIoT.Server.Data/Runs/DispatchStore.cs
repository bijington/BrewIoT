using System.Text;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Server.Data.Contexts;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.Data.Runs;

public sealed partial class DispatchStore(IDbContextFactory<BrewContext> factory, TimeProvider clock, TimeSpan timeout)
{
    const int AttemptLimit = 3;
    static readonly TimeSpan AckWait = TimeSpan.FromSeconds(10);

    static async Task<bool> LockAsync(BrewContext db, Guid id, CancellationToken ct) =>
        await db.Set<Controller>().Where(d => d.Id == id && d.ArchivedUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.LastSeenUtc, d => d.LastSeenUtc), ct) == 1;

    // A single API writer serializes cancellation with the short commit-to-publish interval.
    // No database transaction stays open during network I/O.
    readonly SemaphoreSlim sendGate = new(1);

    public async Task CancelAsync(Guid device, Guid jobId, Guid commandId, DateTimeOffset expiry, CancellationToken ct)
    {
        await sendGate.WaitAsync(ct);
        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (!await LockAsync(db, device, ct)) throw new ControllerUnavailableException();
            var job = await db.Set<ControllerJob>().SingleOrDefaultAsync(j => j.Id == jobId && j.DeviceId == device &&
                j.RequestedState != RequestedState.Closed, ct) ?? throw new ControllerUnavailableException();
            var now = clock.GetUtcNow();
            if (job.RequestedState == RequestedState.CancelPending &&
                await db.Set<OutboxCommand>().AnyAsync(c => c.JobId == jobId && c.Type == "cancelJob" &&
                    c.ExpiresUtc > now && c.Status != CommandStatus.Rejected, ct)) return;
            var start = await db.Set<OutboxCommand>().SingleAsync(c => c.JobId == jobId && c.Type == "startJob", ct);
            if (start.Attempts == 0 && job.ReportedState == null)
            {
                db.Entry(start).CurrentValues.SetValues(start with { Status = CommandStatus.Closed });
                db.Entry(job).CurrentValues.SetValues(job with
                {
                    RequestedState = RequestedState.Closed, FinishedUtc = now,
                    TerminalReason = "cancelledBeforeDispatch", ConcurrencyToken = Guid.NewGuid()
                });
                await db.Set<ActiveDeviceJob>().Where(l => l.JobId == jobId).ExecuteDeleteAsync(ct);
                await db.SaveRunAsync(ct);
                await tx.CommitAsync(ct);
                return;
            }
            var cancel = new ControlCommand(1, "cancelJob", commandId, device, now, expiry, job.Id);
            var payload = Encoding.UTF8.GetString(MqttWire.Encode(cancel).Payload);
            db.Add(new OutboxCommand(commandId, device, job.Id, cancel.Type, payload, now, expiry));
            db.Entry(job).CurrentValues.SetValues(job with
            {
                RequestedState = RequestedState.CancelPending, ConcurrencyToken = Guid.NewGuid()
            });
            await db.Set<OutboxCommand>().Where(c => c.JobId == jobId && c.Type != "cancelJob" &&
                c.AcknowledgedUtc == null).ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CommandStatus.Closed), ct);
            await db.SaveRunAsync(ct);
            await tx.CommitAsync(ct);
        }
        finally { sendGate.Release(); }
    }

    // A broker receipt cannot settle an attempt. The timeout also runs while disconnected.
    public async Task SweepAsync(CancellationToken ct)
    {
        await using var scan = await factory.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow();
        var cutoff = now - AckWait;
        var due = await scan.Set<OutboxCommand>().Where(c =>
            (c.Status == CommandStatus.Sent && c.LastAttemptUtc <= cutoff) ||
            ((c.Status == CommandStatus.Pending || c.Status == CommandStatus.Sent ||
              c.Status == CommandStatus.Uncertain) && c.ExpiresUtc <= now))
            .OrderBy(c => c.ExpiresUtc).Take(64).ToListAsync(ct);
        foreach (var item in due)
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (!await LockAsync(db, item.DeviceId, ct)) continue;
            var changed = await db.Set<OutboxCommand>().Where(c => c.CommandId == item.CommandId &&
                c.Status == item.Status && c.Attempts == item.Attempts)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status,
                    item.ExpiresUtc <= now ? CommandStatus.Expired : CommandStatus.Uncertain), ct);
            if (changed == 1 && item.Type == "startJob")
                await db.Set<ControllerJob>().Where(j => j.Id == item.JobId &&
                    j.RequestedState == RequestedState.DispatchPending)
                    .ExecuteUpdateAsync(s => s.SetProperty(j => j.RequestedState, RequestedState.DispatchUncertain)
                        .SetProperty(j => j.ConcurrencyToken, Guid.NewGuid()), ct);
            await tx.CommitAsync(ct);
        }
    }

    // The immutable revision ID doubles as its one command ID. Start the
    // validity window on first fresh idle contact, even after days offline.
    static async Task<IDeviceCommand?> ReservePolicyAsync(BrewContext db, DeviceState state,
        DateTimeOffset now, CancellationToken ct)
    {
        if (state.FaultFlags != 0 || state.Status is not ("idle" or "completed" or "cancelled")) return null;
        var policy = await db.Set<DevicePolicy>().Where(p => p.DeviceId == state.DeviceId)
            .OrderByDescending(p => p.RevisionNumber).FirstOrDefaultAsync(ct);
        if (policy == null || policy.RevisionNumber == 1 || policy.AcknowledgedUtc != null ||
            state.Timestamp < policy.CreatedUtc || state.PolicyRevision > policy.RevisionNumber) return null;
        var row = await db.Set<OutboxCommand>().FindAsync([policy.Id], ct);
        if (row == null)
        {
            var command = new ConfigurePolicyCommand(1, "configurePolicy", policy.Id, state.DeviceId, now,
                now.AddMinutes(2), policy.RevisionNumber, policy.LossMode == LossMode.Pause ? "pause" : "continue",
                policy.LossTimeoutSeconds, policy.ContinueMaxOfflineSeconds);
            db.Add(new OutboxCommand(policy.Id, state.DeviceId, null, command.Type,
                Encoding.UTF8.GetString(MqttWire.Encode(command).Payload), now, command.ExpiresAtUtc,
                now, 1, CommandStatus.Sent));
            return command;
        }
        return Reserve(row, db, state, now, "configurePolicy", null);
    }

    static async Task<IDeviceCommand?> ReserveAsync(BrewContext db, ControllerJob job, DeviceState state,
        DateTimeOffset now, CancellationToken ct)
    {
        if (state.JobId == job.Id && state.PolicyRevision == job.DevicePolicyRevision && state.FaultFlags == 0)
        {
            if (job.RequestedState == RequestedState.PausePending && state.Status == "running")
                return await ReserveControlAsync(db, state, now, "pauseJob", ct);
            if (job.RequestedState == RequestedState.ResumePending && state.Status == "paused")
                return await ReserveControlAsync(db, state, now, "resumeJob", ct);
        }
        var cancel = job.RequestedState == RequestedState.CancelPending;
        if (cancel ? state.JobId != job.Id :
            job.RequestedState is not (RequestedState.DispatchPending or RequestedState.DispatchUncertain) ||
            state.Status is not ("idle" or "completed" or "cancelled") || state.FaultFlags != 0 || state.PolicyRevision != job.DevicePolicyRevision)
            return null;
        if (cancel) return await ReserveControlAsync(db, state, now, "cancelJob", ct);
        const string type = "startJob";
        var row = await db.Set<OutboxCommand>().SingleOrDefaultAsync(c => c.JobId == job.Id && c.Type == type, ct);
        return row == null ? null : Reserve(row, db, state, now, type, job.Id);
    }

    static IDeviceCommand? Reserve(OutboxCommand row, BrewContext db, DeviceState state, DateTimeOffset now,
        string type, Guid? jobId)
    {
        if (row.Status is not (CommandStatus.Pending or CommandStatus.Uncertain or CommandStatus.Sent)
            || row.Attempts >= AttemptLimit || row.ExpiresUtc <= now || state.Timestamp < row.CreatedUtc ||
            row.LastAttemptUtc is { } last && (now - last < AckWait || state.Timestamp <= last)) return null;
        // A terminal snapshot identifies the previous job for history only.
        var active = state.Status is "completed" or "cancelled" ? null : state.JobId;
        var command = MqttWire.ReadCommand(state.DeviceId, active, now,
            Topics.For(state.DeviceId, Channel.Command),
            1, false, Encoding.UTF8.GetBytes(row.PayloadJson));
        if (command.CommandId != row.CommandId || command.Type != type || command.ExpiresAtUtc != row.ExpiresUtc ||
            row.JobId != jobId || command is StartJobCommand start && start.JobId != jobId ||
            command is ControlCommand control && control.JobId != jobId)
            throw new InvalidDataException("Outbox identity mismatch.");
        db.Entry(row).CurrentValues.SetValues(row with
        {
            Attempts = row.Attempts + 1, LastAttemptUtc = now, Status = CommandStatus.Sent
        });
        return command;
    }
}
