using System.Security.Cryptography;
using System.Text.Json;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Core;

namespace BrewIoT.Device.Runtime;

public sealed partial class ProfileRunner
{
    const int Capacity = 64;
    Receipt[] committedReceipts = [];
    readonly List<Receipt> receipts = [];
    readonly Queue<DeviceEvent> events = new();
    readonly SemaphoreSlim commandGate = new(1);
    (Guid Job, int Index, JobPhase Phase)? lastTransition;
    long stateSequence, eventSequence;

    long sampleSequence;
    public Guid DeviceId => device;
    public BrewIoT.Device.Core.ControlLimits Limits => controller.Limits;

    public Telemetry Reading(decimal? liquidC, decimal? ambientC)
    {
        lock (gate)
        {
            var output = (int)decimal.Round(controller.Demand.SignedFraction * 10000m);
            return new(1, device, BootId, ++sampleSequence, controller.Clock.UtcNow, profile?.Command.JobId,
                profile == null ? null : Current.StageId, liquidC, ambientC, Active ? Current.TargetC : null,
                Math.Max(0, output), Math.Max(0, -output), (long)(controller.Fault | (savedFault ?? ControlFault.None)));
        }
    }
    public Guid BootId { get; } = Guid.NewGuid();

    void RestoreJournal(Checkpoint? saved)
    {
        if (saved == null) return;
        if (saved.Receipts?.Length > Capacity || saved.Events?.Length > Capacity)
            throw new InvalidDataException("Oversized command history.");
        foreach (var receipt in saved.Receipts ?? [])
        {
            if (receipt.Outcome.DeviceId != device) throw new InvalidDataException("Wrong receipt device.");
            receipts.Add(receipt);
        }
        committedReceipts = receipts.ToArray();
        foreach (var item in saved.Events ?? [])
        {
            if (item.DeviceId != device) throw new InvalidDataException("Wrong event device.");
            events.Enqueue(item);
        }
        if (events.TryPeek(out _) && saved.Command.Length > 0)
            lastTransition = (events.Last().JobId, saved.Index, saved.Phase);
    }

    void CaptureTransition()
    {
        if (profile == null) return;
        var current = (profile.Command.JobId, index, phase);
        if (current == lastTransition) return;
        lastTransition = current;
        if (events.Count == Capacity) events.Dequeue();
        var code = phase switch
        {
            JobPhase.Faulted when failure == JobFailure.Control => "safetyTrip",
            JobPhase.RecoveryRequired => "recoveryRequired",
            _ => phase.ToString().ToLowerInvariant()
        };
        events.Enqueue(new(1, device, BootId, Guid.NewGuid(), ++eventSequence, controller.Clock.UtcNow,
            profile.Command.JobId, Current.StageId, code, phase == JobPhase.Paused && connectivityLost
                ? "ConnectivityLost" : failure == JobFailure.None ? null : failure.ToString()));
    }

    public DeviceEvent[] RecentEvents()
    {
        lock (gate) return events.ToArray();
    }

    public Acknowledgement[] RecentOutcomes()
    {
        lock (gate) return committedReceipts.Select(r => r.Outcome).ToArray();
    }

    // The transport is the only command consumer. This lock never serializes control ticks with I/O.
    public async Task<Acknowledgement?> DispatchAsync(Publication packet, CancellationToken ct = default)
    {
        await commandGate.WaitAsync(ct);
        try { return await DispatchOneAsync(packet, ct).ConfigureAwait(false); }
        finally { commandGate.Release(); }
    }

    async Task<Acknowledgement?> DispatchOneAsync(Publication packet, CancellationToken ct)
    {
        if (packet.Payload.Length > StartJobWire.MaxBytes ||
            Topics.Validate(packet.Topic, Channel.Command, packet.Qos, packet.Retain) != device)
            throw new JsonException("Invalid command delivery.");
        var bytes = packet.Payload.ToArray();
        var fingerprint = Convert.ToHexString(SHA256.HashData(bytes));
        var now = controller.Clock.UtcNow;
        IDeviceCommand command;
        Receipt receipt;
        Task<bool>? start = null;
        lock (gate)
        {
            if (disposed || storageError != null) throw new IOException("Device journal unavailable.");
            var previous = receipts.Find(r => r.Fingerprint == fingerprint);
            if (previous != null)
            {
                if (now >= previous.Expires) throw new JsonException("Expired command.");
                return previous.Outcome;
            }
            var active = phase is JobPhase.Completed or JobPhase.Cancelled ? null : profile?.Command.JobId;
            command = MqttWire.ReadCommand(device, active, now, packet.Topic, packet.Qos, packet.Retain, bytes);
            if (receipts.Exists(r => r.Outcome.CommandId == command.CommandId))
                throw new JsonException("Command ID reused with different content.");
            // A read probe always produces current state and has no execution side effect.
            if (command.Type == "requestState") return null;
            if (receipts.Count == Capacity)
            {
                receipts.RemoveAll(r => r.Expires <= now);
                if (receipts.Count == Capacity)
                {
                    if (Active) Pause();
                    throw new IOException("Unexpired command journal full.");
                }
            }
            var job = command is StartJobCommand s ? s.JobId : (command as ControlCommand)?.JobId;
            var accepted = command.Type switch
            {
                "configurePolicy" => Networked && Fresh && phase != JobPhase.Faulted && controller.Fault == 0 &&
                    command is ConfigurePolicyCommand policy && policy.RevisionNumber > PolicyRevision,
                "startJob" => Ready && active == null && phase != JobPhase.Faulted && controller.Fault == 0 &&
                    job != profile?.Command.JobId && command.CommandId != profile?.Command.CommandId,
                "resetFault" => phase == JobPhase.Faulted && Ready && failure != JobFailure.Storage &&
                    (failure != JobFailure.Control || savedFault != null || controller.Fault != ControlFault.None) &&
                    ((savedFault ?? ControlFault.None) & ~(ControlFault.InvalidSample | ControlFault.TemperatureLimit)) == 0 &&
                    controller.TryRecover(),
                "pauseJob" => Active,
                "cancelJob" => active != null && phase != JobPhase.Faulted,
                "resumeJob" => Ready && phase is (JobPhase.Paused or JobPhase.RecoveryRequired),
                _ => false
            };
            if (accepted && command is StartJobCommand candidate)
            {
                try { _ = new Profile(bytes, device, PolicyRevision, controller.Limits); }
                catch (InvalidDataException) { accepted = false; }
            }
            receipt = new(fingerprint, command.ExpiresAtUtc, new(1, command.CommandId, device, BootId, job,
                accepted, accepted ? "accepted" : "rejected", stateSequence, now));
            if (accepted && command is StartJobCommand begin)
                start = StartCoreAsync(begin, receipt, ct);
            else
            {
                // Save() includes the outcome and the resulting phase in one atomic replacement.
                receipts.Add(receipt);
                if (accepted)
                {
                    switch (command.Type)
                    {
                        case "configurePolicy": staged = (ConfigurePolicyCommand)command; break;
                        case "resetFault":
                            phase = JobPhase.Idle;
                            failure = JobFailure.None;
                            savedFault = null;
                            profile = null;
                            timer = null;
                            index = 0;
                            break;
                        case "pauseJob": Pause(); break;
                        case "resumeJob": Resume(); break;
                        case "cancelJob": Cancel(); break;
                    }
                }
            }
        }
        if (start != null) await start.ConfigureAwait(false);
        Task<bool> committed;
        lock (gate)
        {
            if (disposed || storageError != null || !receipts.Contains(receipt))
                throw new IOException("Command was not recorded.");
            committed = SaveAndWait();
        }
        if (!await committed.ConfigureAwait(false)) throw new IOException("Command persistence failed.");
        return receipt.Outcome;
    }

    public DeviceState Snapshot()
    {
        lock (gate)
        {
            var status = phase switch
            {
                JobPhase.Reaching or JobPhase.Holding => "running",
                JobPhase.RecoveryRequired => "paused",
                _ => phase.ToString().ToLowerInvariant()
            };
            return new(1, device, BootId, Guid.NewGuid(), ++stateSequence, controller.Clock.UtcNow, status,
                installed?.RevisionNumber ?? simulationRevision, profile?.Command.JobId, profile == null ? null : Current.StageId,
                (long)(timer?.Held.TotalSeconds ?? 0), (long)(controller.Fault | (savedFault ?? ControlFault.None)),
                phase switch { JobPhase.Holding => "holding", JobPhase.Reaching => "reaching", _ => null });
        }
    }
}
