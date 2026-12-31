using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Core;
using System.Threading.Channels;

namespace BrewIoT.Device.Runtime;

public enum JobPhase { Idle, Starting, Reaching, Holding, Paused, RecoveryRequired, Completed, Cancelled, Faulted }
public enum JobFailure { None, Control, ReachTimeout, Storage }

public sealed record Progress(Guid? JobId, JobPhase Phase, int StageNumber, TimeSpan Held,
    JobFailure Failure, FermentationStep? Stage);

public sealed partial class ProfileRunner : IAsyncDisposable
{
    sealed record Write(Checkpoint Data, TaskCompletionSource<bool>? Completion);
    readonly Channel<Write> writes = System.Threading.Channels.Channel.CreateBounded<Write>(128);
    readonly object gate = new();
    readonly Guid device;
    readonly int policyRevision;
    readonly LocalController controller;
    readonly IDeviceStateStore store;
    readonly Task writer;
    Profile? profile;
    StageTimer? timer;
    JobPhase phase;
    JobFailure failure;
    TimeSpan lastSave;
    int index;
    bool disposed;
    Exception? storageError;

    FermentationStep Current => profile!.Command.Steps[index];
    bool Active => phase is JobPhase.Reaching or JobPhase.Holding;

    public Exception? StorageError { get { lock (gate) return storageError; } }
    public Progress Status
    {
        get
        {
            lock (gate) return new(profile?.Command.JobId, phase, profile == null ? 0 : index + 1,
                timer?.Held ?? TimeSpan.Zero, failure, profile == null ? null : Current);
        }
    }

    public static async Task<ProfileRunner> OpenAsync(Guid device, int policyRevision, LocalController controller,
        IDeviceStateStore store, CancellationToken ct = default)
    {
        controller.Disable();
        if (device == Guid.Empty || policyRevision <= 0) throw new ArgumentException("Provisioned device required.");
        var bytes = await store.LoadAsync(ct);
        return new(device, policyRevision, controller, store, bytes == null ? null : Checkpoint.Decode(bytes));
    }

    ProfileRunner(Guid device, int policyRevision, LocalController controller, IDeviceStateStore store, Checkpoint? saved)
    {
        this.device = device;
        this.policyRevision = policyRevision;
        this.controller = controller;
        this.store = store;
        RestoreJournal(saved);
        if (saved != null && saved.Phase != JobPhase.Idle)
        {
            profile = new(saved.Command, device, policyRevision, controller.Limits);
            index = saved.Index;
            if (index < 0 || index >= profile.Command.Steps.Count) throw new InvalidDataException("Invalid stage.");
            timer = Profile.Timer(Current, saved.HeldTicks, saved.SeekingTicks);
            timer.Suspend();
            failure = saved.Failure;
            phase = saved.Phase is JobPhase.Completed or JobPhase.Cancelled or JobPhase.Faulted
                ? saved.Phase : JobPhase.RecoveryRequired;
        }
        writer = Task.Run(WriteLoopAsync);
    }

    public Task<bool> StartAsync(StartJobCommand command, CancellationToken ct = default) =>
        StartCoreAsync(command, null, ct);

    async Task<bool> StartCoreAsync(StartJobCommand command, Receipt? receipt, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var candidate = new Profile(StartJobWire.Encode(command), device, policyRevision, controller.Limits);
        Task<bool> durable;
        lock (gate)
        {
            if (disposed || storageError != null || controller.Fault != ControlFault.None ||
                phase is not (JobPhase.Idle or JobPhase.Completed or JobPhase.Cancelled) ||
                command.JobId == profile?.Command.JobId || command.CommandId == profile?.Command.CommandId)
                return false;
            MqttWire.ValidateDelivery(candidate.Command, device, null, controller.Clock.UtcNow);
            if (receipt != null) receipts.Add(receipt);
            profile = candidate;
            index = 0;
            timer = Profile.Timer(Current);
            phase = JobPhase.Starting;
            durable = SaveAndWait();
        }
        // No power before durable acceptance. A cancellation during the write wins.
        if (!await durable.ConfigureAwait(false)) return false;
        lock (gate)
        {
            if (disposed || phase != JobPhase.Starting || candidate != profile) return false;
            if (ct.IsCancellationRequested || controller.Clock.UtcNow < command.IssuedAtUtc ||
                controller.Clock.UtcNow >= command.ExpiresAtUtc)
            {
                Finish(JobPhase.Cancelled);
                return false;
            }
            return BeginStage();
        }
    }

    bool BeginStage()
    {
        var mode = Current.ControlMode switch
        {
            "heat" => RegulationMode.Heat, "cool" => RegulationMode.Cool, _ => RegulationMode.Auto
        };
        if (!controller.Start((double)Current.TargetC, mode)) return Finish(JobPhase.Faulted, JobFailure.Control);
        Observe(true);
        return Active;
    }

    public void Tick()
    {
        lock (gate)
        {
            if (disposed || !Active) return;
            if (!controller.Tick((double)Current.TargetC)) Finish(JobPhase.Faulted, JobFailure.Control);
            else Observe(false);
        }
    }

    void Observe(bool entering)
    {
        var now = controller.Clock.MonotonicElapsed;
        if (controller.LastValidatedSample is not { } sample || !controller.Enabled)
        {
            Finish(JobPhase.Faulted, JobFailure.Control);
            return;
        }
        var within = sample.Celsius >= (double)(Current.TargetC - Current.ToleranceC) &&
            sample.Celsius <= (double)(Current.TargetC + Current.ToleranceC);
        var before = phase;
        switch (timer!.Observe(now, within))
        {
            case StageProgress.TimedOut:
                Finish(JobPhase.Faulted, JobFailure.ReachTimeout);
                return;
            case StageProgress.Complete:
                controller.Disable();
                if (controller.Fault != ControlFault.None) Finish(JobPhase.Faulted, JobFailure.Control);
                else if (index + 1 == profile!.Command.Steps.Count) Finish(JobPhase.Completed);
                else
                {
                    index++;
                    timer = Profile.Timer(Current);
                    BeginStage();
                }
                return;
            case StageProgress.Reaching: phase = JobPhase.Reaching; break;
            case StageProgress.Holding: phase = JobPhase.Holding; break;
        }
        if (entering || before != phase || now - lastSave >= TimeSpan.FromMinutes(1)) Save();
    }

    public bool Pause()
    {
        lock (gate)
        {
            if (disposed || !Active) return false;
            controller.Disable();
            if (controller.Fault != ControlFault.None) return Finish(JobPhase.Faulted, JobFailure.Control);
            timer!.Suspend();
            phase = JobPhase.Paused;
            Save();
            return phase == JobPhase.Paused;
        }
    }

    public bool Resume()
    {
        lock (gate)
        {
            if (disposed || phase is not (JobPhase.Paused or JobPhase.RecoveryRequired)) return false;
            return BeginStage();
        }
    }

    public bool Cancel()
    {
        lock (gate)
        {
            if (disposed || !Active && phase is not (JobPhase.Starting or JobPhase.Paused or JobPhase.RecoveryRequired))
                return false;
            Finish(JobPhase.Cancelled);
            return phase == JobPhase.Cancelled;
        }
    }

    bool Finish(JobPhase terminal, JobFailure reason = JobFailure.None)
    {
        controller.Disable();
        if (controller.Fault != ControlFault.None) reason = JobFailure.Control;
        failure = reason;
        phase = failure == JobFailure.None ? terminal : JobPhase.Faulted;
        Save();
        return false;
    }

    // Await outside the control loop before reporting a transition as durable.
    public Task<bool> FlushAsync()
    {
        lock (gate) return disposed || storageError != null ? Task.FromResult(false) :
            profile == null ? Task.FromResult(true) : SaveAndWait();
    }

    Task<bool> SaveAndWait()
    {
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Save(completed);
        return completed.Task;
    }

    void Save(TaskCompletionSource<bool>? completion = null)
    {
        CaptureTransition();
        var checkpoint = new Checkpoint(1, profile?.Payload ?? [], phase, index, timer?.Held.Ticks ?? 0,
            timer?.Seeking.Ticks ?? 0, failure, receipts.ToArray(), events.ToArray());
        if (!writes.Writer.TryWrite(new(checkpoint, completion)))
        {
            StorageFailed(new IOException("Checkpoint queue unavailable."));
            completion?.TrySetResult(false);
        }
        lastSave = controller.Clock.MonotonicElapsed;
    }

    void StorageFailed(Exception ex)
    {
        controller.Disable();
        storageError ??= ex;
        phase = JobPhase.Faulted;
        failure = JobFailure.Storage;
        writes.Writer.TryComplete();
    }

    async Task WriteLoopAsync()
    {
        await foreach (var write in writes.Reader.ReadAllAsync())
        {
            try
            {
                if (StorageError == null)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await store.ReplaceAsync(write.Data.Encode(), timeout.Token).ConfigureAwait(false);
                    lock (gate) committedReceipts = write.Data.Receipts ?? [];
                }
            }
            catch (Exception ex)
            {
                lock (gate) StorageFailed(ex);
            }
            write.Completion?.TrySetResult(StorageError == null);
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (gate)
        {
            if (!disposed)
            {
                controller.Disable();
                if (profile != null && storageError == null)
                {
                    if (controller.Fault != ControlFault.None && (Active || phase == JobPhase.Paused))
                    {
                        phase = JobPhase.Faulted;
                        failure = JobFailure.Control;
                    }
                    Save();
                }
                disposed = true;
                writes.Writer.TryComplete();
            }
        }
        await writer.ConfigureAwait(false);
    }
}
