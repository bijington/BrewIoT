using System.Text;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Server.Data.Contexts;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.Data.Runs;

public sealed partial class DispatchStore
{
    public async Task<bool> OnlineAsync(Guid id, Guid? connection, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var contact = await db.Set<DeviceContact>().FindAsync([id], ct);
        return contact?.Online(connection, clock.GetUtcNow(), timeout) == true;
    }

    // Only live state can trigger a send. History replay never changes the current projection.
    public async Task<bool> ReceiveAsync(Guid connection, IDeviceMessage report, bool retained,
        Func<IDeviceCommand, Guid?, CancellationToken, Task> publish, CancellationToken ct)
    {
        if (retained) return false;
        if (report is DeviceState) await sendGate.WaitAsync(ct);
        try
        {
            var (committed, command) = await ApplyAsync(connection, report, ct);
            if (command != null) await publish(command, (command as ControlCommand)?.JobId, ct);
            return committed;
        }
        finally
        {
            if (report is DeviceState) sendGate.Release();
        }
    }

    async Task<(bool, IDeviceCommand?)> ApplyAsync(Guid connection, IDeviceMessage report, CancellationToken ct)
    {
        var id = report.DeviceId;
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockAsync(db, id, ct)) return (false, null);
        var contact = await db.Set<DeviceContact>().FindAsync([id], ct);
        var now = clock.GetUtcNow();
        bool Fresh(DateTimeOffset stamp) => stamp <= now.AddSeconds(5) && now - stamp < timeout;
        bool Live(Guid boot) => contact?.BootId == boot && contact.Online(connection, now, timeout);
        string Payload() => Encoding.UTF8.GetString(MqttWire.Encode(report).Payload);
        IDeviceCommand? next = null;
        switch (report)
        {
            case DeviceHeartbeat h when Fresh(h.Timestamp):
                if (contact == null)
                {
                    contact = new DeviceContact { DeviceId = id };
                    db.Add(contact);
                }
                else
                {
                    if (h.Timestamp < contact.PulseUtc || (h.SessionId == contact.SessionId
                        ? contact.Disconnected || h.BootId != contact.BootId || h.Sequence <= contact.HeartbeatSequence
                        : h.Timestamp == contact.PulseUtc)) return (false, null);
                    if (h.BootId != contact.BootId)
                    {
                        contact.StateSequence = contact.ReadingSequence = -1;
                        contact.StateEventId = null;
                    }
                    if (h.SessionId != contact.SessionId || !Live(h.BootId)) contact.StateJson = null;
                }
                contact.ConnectionId = connection;
                contact.SessionId = h.SessionId;
                contact.BootId = h.BootId;
                contact.HeartbeatSequence = h.Sequence;
                contact.PulseUtc = h.Timestamp;
                contact.Disconnected = false;
                await db.Set<Controller>().Where(d => d.Id == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.LastSeenUtc, now), ct);
                if (contact.StateJson == null || await db.Set<ActiveDeviceJob>().AnyAsync(l => l.DeviceId == id, ct))
                    next = new ControlCommand(1, "requestState", Guid.NewGuid(), id, now, now.AddSeconds(10));
                break;
            case Availability { Online: false } a when contact?.SessionId == a.SessionId && contact.BootId == a.BootId:
                contact.Disconnected = true;
                break;
            case Capabilities c:
                var json = Payload();
                await db.Set<Controller>().Where(d => d.Id == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.CapabilitiesJson, json), ct);
                break;
            case DeviceEvent e:
                if (!await ReferencesAsync(db, id, e.JobId, e.StageId, ct) ||
                    await db.Set<JobEvent>().AnyAsync(x => x.Id == e.EventId ||
                        (x.DeviceId == id && x.BootId == e.BootId && x.EventSequence == e.Sequence), ct)) return (false, null);
                db.Add(new JobEvent(e.EventId, e.JobId, id, e.BootId, e.Sequence, e.EventType, e.Timestamp, now, Payload()));
                break;
            case Acknowledgement a:
                var row = await db.Set<OutboxCommand>().SingleOrDefaultAsync(c => c.CommandId == a.CommandId &&
                    c.DeviceId == id && c.JobId == a.JobId && c.Attempts > 0 && c.AcknowledgedUtc == null, ct);
                if (row == null || a.Timestamp < row.CreatedUtc || a.Timestamp > now.AddSeconds(5)) return (false, null);
                db.Entry(row).CurrentValues.SetValues(row with
                {
                    AcknowledgedUtc = now, Status = a.Accepted ? CommandStatus.Accepted : CommandStatus.Rejected,
                    RejectionReason = a.Accepted ? null : a.ReasonCode
                });
                if (row.Type == "configurePolicy" && a.Accepted)
                {
                    var policy = await db.Set<DevicePolicy>().SingleAsync(p => p.Id == row.CommandId && p.DeviceId == id, ct);
                    if (policy.AcknowledgedUtc == null)
                        db.Entry(policy).CurrentValues.SetValues(policy with
                        {
                            AcknowledgedUtc = now, ConcurrencyToken = Guid.NewGuid()
                        });
                }
                // The corresponding state may follow the ACK at exactly StateSequence.
                if (contact?.BootId == a.BootId)
                    contact.StateSequence = Math.Max(contact.StateSequence, a.StateSequence - 1);
                if (row.Type == "startJob" && a.Accepted)
                {
                    var job = await db.Set<ControllerJob>().SingleAsync(j => j.Id == row.JobId, ct);
                    db.Entry(job).CurrentValues.SetValues(job with
                    {
                        AcceptedUtc = now, ConcurrencyToken = Guid.NewGuid(),
                        RequestedState = job.RequestedState is RequestedState.DispatchPending or RequestedState.DispatchUncertain
                            ? RequestedState.Running : job.RequestedState
                    });
                }
                break;
            case Telemetry t when Live(t.BootId) && t.SampledUtc <= now.AddSeconds(5):
                if (t.Sequence <= contact!.ReadingSequence || !await ReferencesAsync(db, id, t.JobId, t.StageId, ct))
                    return (false, null);
                contact.ReadingSequence = t.Sequence;
                db.Add(new ControllerReading(Guid.NewGuid(), id, t.BootId, t.Sequence, t.SampledUtc, now, t.LiquidC,
                    t.AmbientC, t.TargetC, t.HeatingTenThousandths / 10000m, t.CoolingTenThousandths / 10000m,
                    t.JobId, t.StageId, t.FaultFlags));
                break;
            case DeviceState state when Live(state.BootId) && Fresh(state.Timestamp):
                if (state.Sequence <= contact!.StateSequence || state.EventId == contact.StateEventId ||
                    state.Timestamp < contact.StateUtc || state.Timestamp < contact.PulseUtc && contact.StateJson == null ||
                    !await ReferencesAsync(db, id, state.JobId, state.StageId, ct)) return (false, null);
                contact.StateSequence = state.Sequence;
                contact.StateEventId = state.EventId;
                contact.StateUtc = state.Timestamp;
                contact.StateJson = Payload();
                next = await ReconcileAsync(db, state, now, ct);
                break;
            default: return (false, null);
        }
        await db.SaveRunAsync(ct);
        await tx.CommitAsync(ct);
        return (true, next);
    }

    static async Task<bool> ReferencesAsync(BrewContext db, Guid id, Guid? job, Guid? stage, CancellationToken ct) =>
        (job == null || await db.Set<ControllerJob>().AnyAsync(j => j.Id == job && j.DeviceId == id, ct)) &&
        (stage == null || await db.Set<RunStage>().AnyAsync(s => s.Id == stage && s.JobId == job, ct));

    static async Task<IDeviceCommand?> ReconcileAsync(BrewContext db, DeviceState state, DateTimeOffset now, CancellationToken ct)
    {
        var lease = await db.Set<ActiveDeviceJob>().FindAsync([state.DeviceId], ct);
        if (lease == null && state.Status == "faulted" && state.JobId != null)
            return await ReserveControlAsync(db, state, now, "resetFault", ct);
        if (lease == null) return await ReservePolicyAsync(db, state, now, ct);
        var job = await db.Set<ControllerJob>().SingleAsync(j => j.Id == lease.JobId, ct);
        if (state.Timestamp < job.CreatedUtc) return null;
        if (state.JobId == job.Id)
        {
            var status = Enum.Parse<ReportedState>(state.Status, true);
            var terminal = status is ReportedState.Completed or ReportedState.Cancelled or ReportedState.Faulted;
            var requested = job.RequestedState;
            if (terminal)
            {
                requested = RequestedState.Closed;
                db.Remove(lease);
            }
            else if (requested is RequestedState.DispatchPending or RequestedState.DispatchUncertain ||
                requested == RequestedState.PausePending && status == ReportedState.Paused ||
                requested == RequestedState.ResumePending && status == ReportedState.Running)
                requested = RequestedState.Running;
            await db.Set<OutboxCommand>().Where(c => c.JobId == job.Id && c.AcknowledgedUtc == null &&
                (terminal || c.Type == "startJob" || status == ReportedState.Paused && c.Type == "pauseJob" ||
                 status == ReportedState.Running && c.Type == "resumeJob")).ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CommandStatus.Closed), ct);
            db.Entry(job).CurrentValues.SetValues(job with
            {
                RequestedState = requested, ReportedState = status, ConcurrencyToken = Guid.NewGuid(),
                StartedUtc = job.StartedUtc ?? (status == ReportedState.Running ? state.Timestamp : null),
                FinishedUtc = terminal ? state.Timestamp : null
            });
            if (state.StageId is Guid stageId)
            {
                var stage = await db.Set<RunStage>().SingleAsync(s => s.Id == stageId, ct);
                var progress = status switch
                {
                    ReportedState.Completed => StageStatus.Completed,
                    ReportedState.Cancelled => StageStatus.Cancelled,
                    ReportedState.Faulted => StageStatus.Faulted,
                    ReportedState.Paused => StageStatus.Paused,
                    ReportedState.Starting => StageStatus.Pending,
                    _ => state.StagePhase == "holding" ? StageStatus.Holding : StageStatus.ReachingTarget
                };
                db.Entry(stage).CurrentValues.SetValues(stage with
                {
                    Status = progress, StartedUtc = stage.StartedUtc ?? state.Timestamp,
                    AccumulatedHoldSeconds = state.AccumulatedHoldSeconds,
                    CompletedUtc = terminal ? state.Timestamp : null
                });
                await db.Set<RunStage>().Where(s => s.JobId == job.Id && s.Order < stage.Order &&
                    s.Status != StageStatus.Completed).ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, StageStatus.Completed)
                        .SetProperty(s => s.CompletedUtc, state.Timestamp), ct);
            }
            if (terminal) return null;
        }
        return await ReserveAsync(db, job, state, now, ct);
    }
}
