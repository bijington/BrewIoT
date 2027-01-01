using System.Text.Json;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Core;
using BrewIoT.Device.Mqtt;
using BrewIoT.Device.Runtime;
using BrewIoT.Device.Simulator;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class DeviceJournalTests
{
    readonly Guid id = Guid.NewGuid();
    readonly SimulationClock clock = new(DateTimeOffset.UnixEpoch);
    readonly MemoryStateStore store = new();

    Task<ProfileRunner> Open(bool connected = false, ThermalPlant? sensor = null)
    {
        var plant = sensor ?? new ThermalPlant(clock);
        var controller = new LocalController(clock, plant, plant, new HysteresisRegulator(0.2),
            new SimulatedWatchdog(clock), new ControlLimits(-5, 40, TimeSpan.FromSeconds(30),
                TimeSpan.FromSeconds(20), default, default, 1, 1));
        return connected ? ProfileRunner.OpenConnectedAsync(id, controller, store) :
            ProfileRunner.OpenAsync(id, 1, controller, store);
    }

    StartJobCommand Start() => new(1, "startJob", Guid.NewGuid(), id, Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), 1, clock.UtcNow, clock.UtcNow.AddMinutes(1),
        [new(1, "Primary", "fermentation", 20, 0.3m, "auto", "fromStageStart", 600, 0, null, Guid.NewGuid())]);

    ControlCommand Control(string type, Guid job) => new(1, type, Guid.NewGuid(), id,
        clock.UtcNow, clock.UtcNow.AddMinutes(1), job);

    ConfigurePolicyCommand Policy(string mode, long? maximum = null) =>
        new(1, "configurePolicy", Guid.NewGuid(), id, clock.UtcNow, clock.UtcNow.AddMinutes(2), 2, mode, 15, maximum);

    [Theory]
    [InlineData(JobPhase.Idle)]
    [InlineData(JobPhase.Cancelled)]
    [InlineData(JobPhase.Completed)]
    [InlineData(JobPhase.RecoveryRequired)]
    public async Task StopSurvivesRestartAndBlocksDirectAndRemoteExecution(JobPhase phase)
    {
        var plant = new ThermalPlant(clock);
        LocalController Controller() => new(clock, plant, plant, new HysteresisRegulator(0.2),
            new SimulatedWatchdog(clock), new ControlLimits(-5, 40, TimeSpan.FromSeconds(30),
                TimeSpan.FromSeconds(20), default, default, 1, 1));
        var command = Start();
        var first = Controller();
        await using (var runner = await ProfileRunner.OpenAsync(id, 1, first, store))
        {
            if (phase != JobPhase.Idle) Assert.True(await runner.StartAsync(command));
            if (phase == JobPhase.Cancelled) Assert.True(runner.Cancel());
            if (phase == JobPhase.Completed)
            {
                for (var i = 0; i < 600; i++)
                {
                    clock.Advance(TimeSpan.FromSeconds(1));
                    runner.Tick();
                }
                Assert.Equal(phase, runner.Status.Phase);
            }
            if (phase != JobPhase.RecoveryRequired) first.Stop();
        }
        if (phase == JobPhase.RecoveryRequired)
        {
            var second = Controller();
            await using var recovered = await ProfileRunner.OpenAsync(id, 1, second, store);
            second.Stop();
        }
        var local = Controller();
        await using var next = await ProfileRunner.OpenAsync(id, 1, local, store);
        Assert.Equal(phase, next.Status.Phase);
        Assert.Equal((long)ControlFault.LocalStop, next.Snapshot().FaultFlags);
        Assert.False(local.TryRecover());
        if (phase == JobPhase.RecoveryRequired)
        {
            Assert.False(next.Resume());
            Assert.False((await next.DispatchAsync(MqttWire.Encode(Control("resumeJob", command.JobId))))!.Accepted);
        }
        else
        {
            Assert.False(await next.StartAsync(Start()));
            Assert.False((await next.DispatchAsync(MqttWire.Encode(Start())))!.Accepted);
        }
        Assert.Equal(0, plant.Demand.SignedFraction);
        Assert.True(local.ResetFault());
        Assert.True(phase == JobPhase.RecoveryRequired ? next.Resume() : await next.StartAsync(Start()));
    }

    [Theory]
    [InlineData("pause", null, 15)]
    [InlineData("continue", 25L, 25)]
    public async Task OfflineDeadlineFreezesUntilExplicitOnlineResume(string mode, long? maximum, int limit)
    {
        var plant = new ThermalPlant(clock);
        await using var runner = await Open(true, plant);
        runner.ConfirmHeartbeat();
        Assert.Null(runner.Snapshot().PolicyRevision);
        Assert.False((await runner.DispatchAsync(MqttWire.Encode(Start())))!.Accepted);
        Assert.True((await runner.DispatchAsync(MqttWire.Encode(Policy(mode, maximum))))!.Accepted);
        Assert.False((await runner.DispatchAsync(MqttWire.Encode(Start())))!.Accepted);
        Assert.True(await runner.StartAsync(Start() with { DevicePolicyRevision = 2 }));
        await Assert.ThrowsAsync<JsonException>(() => runner.DispatchAsync(MqttWire.Encode(Policy("pause") with { RevisionNumber = 3 })));
        for (var second = 1; second < limit; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            runner.Tick();
            Assert.Equal(JobPhase.Holding, runner.Status.Phase);
        }
        var held = runner.Status.Held;
        clock.Advance(TimeSpan.FromSeconds(1));
        runner.Tick();
        Assert.Equal(JobPhase.Paused, runner.Status.Phase);
        Assert.Equal(0, plant.Demand.SignedFraction);
        Assert.Equal("ConnectivityLost", runner.RecentEvents().Last().ReasonCode);
        Assert.False(runner.Resume());
        clock.Advance(TimeSpan.FromHours(1));
        runner.ConfirmHeartbeat();
        Assert.Equal(JobPhase.Paused, runner.Status.Phase);
        Assert.True(runner.Resume());
        Assert.Equal(held, runner.Status.Held);
    }

    [Fact]
    public async Task UnlimitedContinueStillRequiresRecoveryAndTripsOnBadSensor()
    {
        var command = Policy("continue");
        var packet = MqttWire.Encode(command);
        await using (var first = await Open(true))
        {
            first.ConfirmHeartbeat();
            Assert.True((await first.DispatchAsync(packet))!.Accepted);
            Assert.False((await first.DispatchAsync(MqttWire.Encode(Policy("pause") with { RevisionNumber = 1 })))!.Accepted);
        }
        await using (var second = await Open(true))
        {
            Assert.Equal(2, second.Snapshot().PolicyRevision);
            Assert.False(await second.StartAsync(Start() with { DevicePolicyRevision = 2 }));
            second.ConfirmHeartbeat();
            Assert.True((await second.DispatchAsync(packet))!.Accepted);
            Assert.True(await second.StartAsync(Start() with { DevicePolicyRevision = 2 }));
        }
        var plant = new ThermalPlant(clock, initialC: 20, ambientC: 20);
        await using var runner = await Open(true, plant);
        runner.ConfirmHeartbeat();
        Assert.Equal(JobPhase.RecoveryRequired, runner.Status.Phase);
        Assert.True(runner.Resume());
        for (int i = 0; i < 5; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(10));
            runner.Tick();
            Assert.Equal(JobPhase.Holding, runner.Status.Phase);
        }
        plant.Failure = SensorFailure.Missing;
        runner.Tick();
        Assert.Equal(JobFailure.Control, runner.Status.Failure);
        Assert.Equal(0, plant.Demand.SignedFraction);
    }

    [Fact]
    public async Task LateHeartbeatCannotEraseMissedDeadlineOrPauseAnotherDevice()
    {
        var other = new DeviceJournalTests();
        await using var pause = await Open(true);
        await using var keep = await other.Open(true);
        pause.ConfirmHeartbeat();
        keep.ConfirmHeartbeat();
        await pause.DispatchAsync(MqttWire.Encode(Policy("pause")));
        await keep.DispatchAsync(MqttWire.Encode(other.Policy("continue")));
        Assert.True(await pause.StartAsync(Start() with { DevicePolicyRevision = 2 }));
        Assert.True(await keep.StartAsync(other.Start() with { DevicePolicyRevision = 2 }));
        clock.Advance(TimeSpan.FromSeconds(15));
        other.clock.Advance(TimeSpan.FromSeconds(15));
        pause.ConfirmHeartbeat();
        keep.ConfirmHeartbeat();
        Assert.Equal(JobPhase.Paused, pause.Status.Phase);
        Assert.Equal(JobPhase.Holding, keep.Status.Phase);
    }

    [Fact]
    public async Task ExpiredDeliveryDoesNotExpireInstalledPolicyAndShortGapsReset()
    {
        var packet = MqttWire.Encode(Policy("pause"));
        await using var runner = await Open(true);
        runner.ConfirmHeartbeat();
        Assert.True((await runner.DispatchAsync(packet))!.Accepted);
        clock.Advance(TimeSpan.FromMinutes(2));
        runner.ConfirmHeartbeat();
        await Assert.ThrowsAsync<JsonException>(() => runner.DispatchAsync(packet));
        Assert.True(await runner.StartAsync(Start() with { DevicePolicyRevision = 2 }));
        for (int i = 0; i < 2; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(14));
            runner.Tick();
            runner.ConfirmHeartbeat();
        }
        Assert.Equal(TimeSpan.FromSeconds(28), runner.Status.Held);
        Assert.Equal(JobPhase.Holding, runner.Status.Phase);
    }

    [Fact]
    public async Task PolicyFailureCannotExposeAnInstalledRevision()
    {
        await using var runner = await Open(true);
        runner.ConfirmHeartbeat();
        Assert.Throws<JsonException>(() => MqttWire.Encode(Policy("continue", 14)));
        Assert.Throws<JsonException>(() => MqttWire.Encode(Policy("pause") with { LossTimeoutSeconds = long.MaxValue }));
        store.FailWrites = true;
        await Assert.ThrowsAsync<IOException>(() => runner.DispatchAsync(MqttWire.Encode(Policy("pause"))));
        Assert.Null(runner.Snapshot().PolicyRevision);
        Assert.Empty(runner.RecentOutcomes());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResetAfterRebootRequiresRecoveredSensorAndCannotOverrideStop(bool localStop)
    {
        var plant = new ThermalPlant(clock);
        var controller = new LocalController(clock, plant, plant, new HysteresisRegulator(0.2),
            new SimulatedWatchdog(clock), new ControlLimits(-5, 40, TimeSpan.FromSeconds(30),
                TimeSpan.FromSeconds(20), default, default, 1, 1));
        var command = Start();
        await using (var first = await ProfileRunner.OpenAsync(id, 1, controller, store))
        {
            Assert.True(await first.StartAsync(command));
            if (localStop) controller.Stop();
            else plant.Failure = SensorFailure.Missing;
            first.Tick();
            Assert.Equal(JobPhase.Faulted, first.Status.Phase);
        }
        var sensor = new ThermalPlant(clock) { Failure = SensorFailure.Missing };
        await using var runner = await Open(sensor: sensor);
        Assert.NotEqual(0, runner.Snapshot().FaultFlags);
        await Assert.ThrowsAsync<JsonException>(() =>
            runner.DispatchAsync(MqttWire.Encode(Control("resetFault", Guid.NewGuid()))));
        var bad = MqttWire.Encode(Control("resetFault", command.JobId));
        Assert.False((await runner.DispatchAsync(bad))!.Accepted);
        sensor.Failure = SensorFailure.None;
        Assert.False((await runner.DispatchAsync(bad))!.Accepted);
        var reset = MqttWire.Encode(Control("resetFault", command.JobId));
        var result = await runner.DispatchAsync(reset);
        Assert.Equal(!localStop, result!.Accepted);
        Assert.Equal(result, await runner.DispatchAsync(reset));
        Assert.Equal(localStop ? JobPhase.Faulted : JobPhase.Idle, runner.Status.Phase);
        Assert.Equal(0, sensor.Demand.SignedFraction);
    }

    [Fact]
    public async Task LostAckAndRebootReplayOriginalWithoutRestart()
    {
        var command = Start();
        var packet = MqttWire.Encode(command);
        Acknowledgement? original;
        DeviceEvent[] events;
        await using (var first = await Open())
        {
            original = await first.DispatchAsync(packet);
            Assert.True(original!.Accepted);
            clock.Advance(TimeSpan.FromSeconds(5));
            first.Tick();
            Assert.Equal(original, await first.DispatchAsync(packet));
            Assert.Equal(TimeSpan.FromSeconds(5), first.Status.Held);
            Assert.Equal(command.Steps[0].StageId, first.Snapshot().StageId);
            Assert.Equal(command.Steps[0].StageId, first.Reading(19, null).StageId);
            events = first.RecentEvents();
            Assert.Equal(new[] { "starting", "holding" }, events.Select(e => e.EventType));
        }
        await using var next = await Open();
        Assert.Equal(events, next.RecentEvents());
        Assert.Equal(original, await next.DispatchAsync(packet));
        Assert.Equal(JobPhase.RecoveryRequired, next.Status.Phase);
        Assert.NotEqual(original.BootId, next.BootId);
        Assert.Equal(0, next.Reading(19, null).HeatingTenThousandths);
    }

    [Fact]
    public async Task DuplicateControlAfterAnotherCommandCannotUndoProgress()
    {
        await using var runner = await Open();
        var start = Start();
        await runner.DispatchAsync(MqttWire.Encode(start));
        var pause = MqttWire.Encode(Control("pauseJob", start.JobId));
        var a = await runner.DispatchAsync(pause);
        Assert.True(a!.Accepted);
        await runner.DispatchAsync(MqttWire.Encode(Control("resumeJob", start.JobId)));
        Assert.Equal(a, await runner.DispatchAsync(pause));
        Assert.Equal(JobPhase.Reaching, runner.Status.Phase);
        var cancel = MqttWire.Encode(Control("cancelJob", start.JobId));
        var cancelled = await runner.DispatchAsync(cancel);
        Assert.Equal(cancelled, await runner.DispatchAsync(cancel));
        Assert.Equal(JobPhase.Cancelled, runner.Status.Phase);
    }

    [Fact]
    public async Task RejectsInvalidDeliveryAndConflictingReuse()
    {
        await using var runner = await Open();
        var command = Start();
        var packet = MqttWire.Encode(command);
        foreach (var bad in new[] { packet with { Retain = true }, packet with { Qos = 0 },
            packet with { Topic = Topics.For(Guid.NewGuid(), Channel.Command) },
            MqttWire.Encode(command with { DeviceId = Guid.NewGuid() }) })
            await Assert.ThrowsAsync<JsonException>(() => runner.DispatchAsync(bad));
        Assert.Equal(JobPhase.Idle, runner.Status.Phase);
        await runner.DispatchAsync(packet);
        await Assert.ThrowsAsync<JsonException>(() => runner.DispatchAsync(
            MqttWire.Encode(command with { BatchId = Guid.NewGuid() })));
        clock.Advance(TimeSpan.FromMinutes(1));
        await Assert.ThrowsAsync<JsonException>(() => runner.DispatchAsync(packet));
        Assert.Single(runner.RecentOutcomes());
    }

    [Fact]
    public async Task InvalidPolicyOutcomePersistsEvenWhileIdle()
    {
        var packet = MqttWire.Encode(Start() with { DevicePolicyRevision = 2 });
        Acknowledgement? rejected;
        await using (var runner = await Open())
        {
            rejected = await runner.DispatchAsync(packet);
            Assert.False(rejected!.Accepted);
        }
        await using var next = await Open();
        Assert.Equal(rejected, await next.DispatchAsync(packet));
        Assert.Equal(JobPhase.Idle, next.Status.Phase);
    }

    [Fact]
    public async Task SaturationNeverEvictsAnUnexpiredOutcome()
    {
        await using var runner = await Open();
        var command = Start();
        var first = await runner.DispatchAsync(MqttWire.Encode(command));
        for (var i = 1; i < 64; i++)
            await runner.DispatchAsync(MqttWire.Encode(Control(i % 2 == 1 ? "pauseJob" : "resumeJob", command.JobId)));
        Assert.Equal(64, runner.RecentEvents().Length);
        await Assert.ThrowsAsync<IOException>(() => runner.DispatchAsync(MqttWire.Encode(Control("resumeJob", command.JobId))));
        Assert.Equal(JobPhase.Paused, runner.Status.Phase);
        Assert.Equal(first, await runner.DispatchAsync(MqttWire.Encode(command)));
        Assert.Equal(64, runner.RecentOutcomes().Length);
    }

    [Fact]
    public async Task TelemetryIsBoundedWithoutANetworkWorker()
    {
        await using var runner = await Open();
        var link = new DeviceConnection(runner, new Uri("mqtts://localhost:8883"), ".", "Test", "1", clock);
        await runner.DispatchAsync(MqttWire.Encode(Start()));
        for (var n = 0; n < 1000; n++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(10));
            runner.Tick();
            link.Offer(runner.Reading(19, 21));
        }
        Assert.Equal(999, link.Dropped);
        Assert.Equal(TimeSpan.FromSeconds(10), runner.Status.Held);
        Assert.Throws<ArgumentException>(() =>
            new DeviceConnection(runner, new Uri("mqtt://localhost:1883"), ".", "Test", "1", clock));
    }
}
