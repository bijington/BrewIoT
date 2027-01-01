using System.Text;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Server.Data.Contexts;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.Data.Runs;

public sealed partial class DispatchStore
{
    internal static async Task<DeviceState> LiveStateAsync(BrewContext db, Guid id, Guid? connection,
        DateTimeOffset now, TimeSpan timeout, CancellationToken ct)
    {
        var contact = await db.Set<DeviceContact>().FindAsync([id], ct);
        if (contact?.Online(connection, now, timeout) != true || contact.StateJson == null ||
            contact.StateUtc is not { } stamp || now - stamp >= timeout)
            throw new ControllerUnavailableException();
        return (DeviceState)MqttWire.ReadReport(Channel.State, Topics.For(id, Channel.State), 1, false,
            Encoding.UTF8.GetBytes(contact.StateJson));
    }

    public Task<ControllerJob> StartAsync(Guid device, Guid batch, Guid? connection, CancellationToken ct,
        int? expectedPolicy = null, bool preflight = false) =>
        new RunStore(factory, clock).QueueAsync(device, batch, null, Guid.NewGuid(),
            clock.GetUtcNow().AddMinutes(2), connection, timeout, ct, expectedPolicy, preflight);

    public async Task ControlAsync(Guid device, Guid jobId, string type, Guid? connection, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (type == "cancelJob")
        {
            await CancelAsync(device, jobId, Guid.NewGuid(), now.AddMinutes(2), ct);
            return;
        }
        await sendGate.WaitAsync(ct);
        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (!await LockAsync(db, device, ct)) throw new ControllerUnavailableException();
            var job = await db.Set<ControllerJob>().SingleOrDefaultAsync(j => j.Id == jobId && j.DeviceId == device, ct)
                ?? throw new KeyNotFoundException();
            now = clock.GetUtcNow();
            var state = await LiveStateAsync(db, device, connection, now, timeout, ct);
            if (state.JobId != jobId || state.PolicyRevision != job.DevicePolicyRevision ||
                job.RequestedState == RequestedState.CancelPending) throw new ControllerUnavailableException();
            var reset = type == "resetFault";
            var lease = await db.Set<ActiveDeviceJob>().FindAsync([device], ct);
            if (reset ? lease != null || job.ReportedState != ReportedState.Faulted || state.Status != "faulted" :
                lease?.JobId != jobId || state.FaultFlags != 0 ||
                (type, state.Status) is not (("pauseJob", "running") or ("resumeJob", "paused")))
                throw new ControllerUnavailableException();

            if (await db.Set<OutboxCommand>().AnyAsync(c => c.JobId == jobId && c.Type == type && c.ExpiresUtc > now &&
                (c.Status == CommandStatus.Pending || c.Status == CommandStatus.Sent || c.Status == CommandStatus.Uncertain), ct))
                throw new ControllerUnavailableException();
            var command = new ControlCommand(1, type, Guid.NewGuid(), device, now, now.AddMinutes(2), jobId);
            db.Add(new OutboxCommand(command.CommandId, device, jobId, type,
                Encoding.UTF8.GetString(MqttWire.Encode(command).Payload), now, command.ExpiresAtUtc));
            if (!reset)
                db.Entry(job).CurrentValues.SetValues(job with
                {
                    RequestedState = type == "pauseJob" ? RequestedState.PausePending : RequestedState.ResumePending,
                    ConcurrencyToken = Guid.NewGuid()
                });
            await db.SaveRunAsync(ct);
            await tx.CommitAsync(ct);
        }
        finally { sendGate.Release(); }
    }

    static async Task<IDeviceCommand?> ReserveControlAsync(BrewContext db, DeviceState state, DateTimeOffset now,
        string type, CancellationToken ct)
    {
        var row = await db.Set<OutboxCommand>().Where(c => c.JobId == state.JobId && c.Type == type)
            .OrderByDescending(c => c.CreatedUtc).FirstOrDefaultAsync(ct);
        return row == null ? null : Reserve(row, db, state, now, type, state.JobId);
    }
}
