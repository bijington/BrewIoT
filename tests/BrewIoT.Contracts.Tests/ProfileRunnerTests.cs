using System.Text.Json;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Core;
using BrewIoT.Device.Runtime;
using BrewIoT.Device.Simulator;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class ProfileRunnerTests
{
    static readonly Guid Device = Guid.NewGuid();
    static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    static readonly FermentationStep Stage = new(1, "Primary", "fermentation", 19, 0.5m, "auto", "fromTarget", 10, 2, 20);
    static StartJobCommand Command(params FermentationStep[] stages) => new(1, "startJob", Guid.NewGuid(), Device,
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, Now, Now.AddMinutes(1), stages.Length == 0 ? [Stage] : stages);

    sealed class Rig : ITemperatureSensor
    {
        public readonly SimulationClock Clock = new(Now);
        public readonly LocalController Controller;
        public readonly ThermalPlant Plant;
        public double Temperature = 19;

        public Rig(decimal cool = 1)
        {
            Plant = new ThermalPlant(Clock);
            Controller = new LocalController(Clock, this, Plant, new HysteresisRegulator(0.2),
                new SimulatedWatchdog(Clock), new ControlLimits(0, 35, TimeSpan.FromSeconds(30),
                    TimeSpan.FromSeconds(25), TimeSpan.Zero, TimeSpan.Zero, 1, cool));
        }

        public bool TryReadLatest(out TemperatureSample sample)
        {
            sample = new(Temperature, Clock.MonotonicElapsed);
            return true;
        }

        public Task<ProfileRunner> Open(IDeviceStateStore? store = null) =>
            ProfileRunner.OpenAsync(Device, 1, Controller, store ?? new MemoryStateStore());

        public void Tick(ProfileRunner runner, int seconds, double temperature = 19)
        {
            Clock.Advance(TimeSpan.FromSeconds(seconds));
            Temperature = temperature;
            runner.Tick();
        }
    }

    [Fact]
    public async Task ReacquiresBandAndNeverCarriesExtraTimeToNextStage()
    {
        var rig = new Rig();
        await using var runner = await rig.Open();
        var stages = new[] { Stage, Stage with { Order = 2, TargetC = 25, TimingMode = "fromStageStart" } };
        var command = Command(stages);
        Assert.True(await runner.StartAsync(command));
        Assert.False(await runner.StartAsync(command));
        Assert.False(await runner.StartAsync(Command()));
        stages[1] = stages[1] with { TargetC = 100 };
        rig.Tick(runner, 5, 19.5);
        Assert.Equal(TimeSpan.FromSeconds(3), runner.Status.Held);
        rig.Tick(runner, 2, 20);
        Assert.Equal(JobPhase.Reaching, runner.Status.Phase);
        rig.Tick(runner, 1);
        rig.Tick(runner, 2);
        Assert.Equal(TimeSpan.FromSeconds(3), runner.Status.Held);
        rig.Tick(runner, 9);
        Assert.Equal(2, runner.Status.StageNumber);
        Assert.Equal(25, runner.Status.Stage!.TargetC);
        Assert.Equal(TimeSpan.Zero, runner.Status.Held);
        Assert.True(rig.Plant.Demand.SignedFraction > 0);
        rig.Tick(runner, 10);
        Assert.Equal(JobPhase.Completed, runner.Status.Phase);
        Assert.Equal(0, rig.Plant.Demand.SignedFraction);
        Assert.False(runner.Resume());
    }

    [Fact]
    public async Task EntireProfileMustBeExecutableBeforeAnyDemand()
    {
        var rig = new Rig { Temperature = 10 };
        await using var runner = await rig.Open();
        var second = Stage with { Order = 2 };
        await Assert.ThrowsAsync<JsonException>(() => runner.StartAsync(Command(Stage, second with { Phase = "boil" })));
        foreach (var invalid in new[] { second with { TargetC = 35 }, second with { DurationSeconds = long.MaxValue },
            second with { ReachTimeoutSeconds = 1 } })
            await Assert.ThrowsAsync<InvalidDataException>(() => runner.StartAsync(Command(Stage, invalid)));
        await Assert.ThrowsAsync<InvalidDataException>(() => runner.StartAsync(Command() with { DevicePolicyRevision = 2 }));
        await Assert.ThrowsAsync<InvalidDataException>(() => runner.StartAsync(Command() with { DeviceId = Guid.NewGuid() }));
        await Assert.ThrowsAsync<JsonException>(() => runner.StartAsync(Command() with
            { IssuedAtUtc = Now.AddMinutes(-1), ExpiresAtUtc = Now }));
        Assert.Equal(JobPhase.Idle, runner.Status.Phase);
        Assert.Equal(0, rig.Plant.Demand.SignedFraction);
        await using var heatOnly = await new Rig(0).Open();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            heatOnly.StartAsync(Command(Stage with { ControlMode = "heat" }, second with { ControlMode = "cool" })));
    }

    [Theory]
    [InlineData("heat", 23)]
    [InlineData("cool", 16)]
    public async Task DirectionIsRestrictedAndTimeoutIsTerminal(string mode, double temperature)
    {
        var rig = new Rig { Temperature = temperature };
        await using var runner = await rig.Open();
        Assert.True(await runner.StartAsync(Command(Stage with { ControlMode = mode })));
        Assert.Equal(0, rig.Plant.Demand.SignedFraction);
        rig.Tick(runner, 20, temperature);
        Assert.Equal(JobFailure.ReachTimeout, runner.Status.Failure);
        Assert.Equal(JobPhase.Faulted, runner.Status.Phase);
        Assert.False(runner.Resume());
        Assert.False(runner.Cancel());
    }

    [Fact]
    public async Task PauseStopsOutputAndResumePreflightsAndRestabilises()
    {
        var rig = new Rig();
        await using var runner = await rig.Open();
        await runner.StartAsync(Command());
        rig.Tick(runner, 6, 18.6);
        Assert.True(rig.Plant.Demand.SignedFraction > 0);
        Assert.True(runner.Pause());
        Assert.Equal(0, rig.Plant.Demand.SignedFraction);
        rig.Tick(runner, 1000);
        Assert.True(runner.Resume());
        rig.Tick(runner, 2);
        Assert.Equal(TimeSpan.FromSeconds(4), runner.Status.Held);
        Assert.True(runner.Pause());
        rig.Temperature = double.NaN;
        Assert.False(runner.Resume());
        Assert.Equal(JobFailure.Control, runner.Status.Failure);
        Assert.Equal(0, rig.Plant.Demand.SignedFraction);
    }

    [Fact]
    public async Task DiskRestartRequiresRecoveryAndPreservesOnlyPoweredHold()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var rig = new Rig();
            var command = Command();
            await using (var first = await rig.Open(new FileStateStore(path)))
            {
                await first.StartAsync(command);
                rig.Tick(first, 6);
                Assert.True(await first.FlushAsync());
            }
            var reboot = new Rig();
            reboot.Clock.Advance(TimeSpan.FromDays(2));
            await using (var second = await reboot.Open(new FileStateStore(path)))
            {
                Assert.Equal(JobPhase.RecoveryRequired, second.Status.Phase);
                reboot.Tick(second, 1000);
                Assert.Equal(0, reboot.Plant.Demand.SignedFraction);
                Assert.Equal(TimeSpan.FromSeconds(4), second.Status.Held);
                Assert.True(second.Resume());
                reboot.Tick(second, 7);
                Assert.Equal(TimeSpan.FromSeconds(9), second.Status.Held);
                Assert.True(second.Cancel());
                Assert.True(await second.FlushAsync());
            }
            await using var terminal = await new Rig().Open(new FileStateStore(path));
            Assert.Equal(JobPhase.Cancelled, terminal.Status.Phase);
            Assert.False(terminal.Resume());
            Assert.False(await terminal.StartAsync(command));
            var bytes = await File.ReadAllBytesAsync(path);
            bytes[^1] ^= 1;
            await File.WriteAllBytesAsync(path, bytes);
            await Assert.ThrowsAsync<InvalidDataException>(() => new Rig().Open(new FileStateStore(path)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task WriteFailureLatchesOffBeforeOrDuringExecution()
    {
        var rig = new Rig { Temperature = 16 };
        var store = new MemoryStateStore { FailWrites = true };
        await using (var failed = await rig.Open(store))
        {
            Assert.False(await failed.StartAsync(Command()));
            Assert.Equal(JobFailure.Storage, failed.Status.Failure);
            Assert.Equal(0, rig.Plant.Demand.SignedFraction);
        }
        store.FailWrites = false;
        await using var runner = await rig.Open(store);
        Assert.True(await runner.StartAsync(Command()));
        Assert.True(await runner.FlushAsync());
        Assert.True(rig.Plant.Demand.SignedFraction > 0);
        store.FailWrites = true;
        Assert.False(await runner.FlushAsync());
        Assert.IsType<IOException>(runner.StorageError);
        Assert.Equal(0, rig.Plant.Demand.SignedFraction);
    }

    [Fact]
    public async Task PauseFreezesReachBudgetAndResumeRequiresBandEvenFromStageStart()
    {
        var rig = new Rig { Temperature = 15 };
        await using var runner = await rig.Open();
        await runner.StartAsync(Command(Stage with { TimingMode = "fromStageStart", ReachTimeoutSeconds = 6 }));
        rig.Tick(runner, 4, 15);
        Assert.Equal(TimeSpan.FromSeconds(4), runner.Status.Held);
        Assert.True(runner.Pause());
        rig.Tick(runner, 300, 15);
        Assert.True(runner.Resume());
        rig.Tick(runner, 1, 15);
        Assert.Equal(JobPhase.Reaching, runner.Status.Phase);
        Assert.Equal(TimeSpan.FromSeconds(4), runner.Status.Held);
        rig.Tick(runner, 1, 15);
        Assert.Equal(JobFailure.ReachTimeout, runner.Status.Failure);
        Assert.Equal(0, rig.Plant.Demand.SignedFraction);
    }

    [Fact]
    public async Task WatchdogFaultSurvivesRebootAndPreventsCompletion()
    {
        var rig = new Rig { Temperature = 15 };
        var store = new MemoryStateStore();
        await using (var runner = await rig.Open(store))
        {
            Assert.True(await runner.StartAsync(Command()));
            rig.Clock.Advance(TimeSpan.FromSeconds(25));
            Assert.Equal(0, rig.Plant.Demand.SignedFraction);
            runner.Tick();
            Assert.Equal(JobFailure.Control, runner.Status.Failure);
            Assert.True(await runner.FlushAsync());
        }
        await using var reboot = await new Rig().Open(store);
        Assert.Equal(JobPhase.Faulted, reboot.Status.Phase);
        Assert.False(reboot.Resume());
    }

    [Fact]
    public async Task CompletedStageIsNotReplayedAfterRecovery()
    {
        var store = new MemoryStateStore();
        var rig = new Rig();
        await using (var runner = await rig.Open(store))
        {
            await runner.StartAsync(Command(Stage, Stage with { Order = 2, TargetC = 17 }));
            rig.Tick(runner, 12);
            Assert.Equal(2, runner.Status.StageNumber);
            Assert.True(rig.Plant.Demand.SignedFraction < 0);
            Assert.True(await runner.FlushAsync());
        }
        var fresh = new Rig();
        await using var restored = await fresh.Open(store);
        Assert.Equal(2, restored.Status.StageNumber);
        Assert.Equal(0, fresh.Plant.Demand.SignedFraction);
        Assert.True(restored.Resume());
        Assert.True(fresh.Plant.Demand.SignedFraction < 0);
        Assert.True(restored.Cancel());
        Assert.Equal(0, fresh.Plant.Demand.SignedFraction);
    }

    sealed class BlockedStore : IDeviceStateStore
    {
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<byte[]?> LoadAsync(CancellationToken token) => Task.FromResult<byte[]?>(null);
        public Task ReplaceAsync(ReadOnlyMemory<byte> data, CancellationToken token) => Release.Task.WaitAsync(token);
    }

    [Fact]
    public async Task ExpiryDuringAcceptanceCannotStartLater()
    {
        var rig = new Rig { Temperature = 10 };
        var store = new BlockedStore();
        await using var runner = await rig.Open(store);
        var pending = runner.StartAsync(Command());
        rig.Clock.Advance(TimeSpan.FromMinutes(1));
        store.Release.SetResult();
        Assert.False(await pending);
        Assert.Equal(JobPhase.Cancelled, runner.Status.Phase);
        Assert.Equal(0, rig.Plant.Demand.SignedFraction);
    }

    [Fact]
    public async Task CancelWhileAcceptanceIsPendingCannotStartLater()
    {
        var rig = new Rig { Temperature = 10 };
        var store = new BlockedStore();
        await using var runner = await rig.Open(store);
        var pending = runner.StartAsync(Command());
        Assert.Equal(JobPhase.Starting, runner.Status.Phase);
        Assert.Equal(0, rig.Plant.Demand.SignedFraction);
        Assert.True(runner.Cancel());
        store.Release.SetResult();
        Assert.False(await pending);
        Assert.Equal(JobPhase.Cancelled, runner.Status.Phase);
        Assert.Equal(0, rig.Plant.Demand.SignedFraction);
    }
}
