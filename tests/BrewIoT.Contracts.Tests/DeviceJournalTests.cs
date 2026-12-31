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

    Task<ProfileRunner> Open()
    {
        var plant = new ThermalPlant(clock);
        var controller = new LocalController(clock, plant, plant, new HysteresisRegulator(0.2),
            new SimulatedWatchdog(clock), new ControlLimits(-5, 40, TimeSpan.FromSeconds(30),
                TimeSpan.FromSeconds(20), default, default, 1, 1));
        return ProfileRunner.OpenAsync(id, 1, controller, store);
    }

    StartJobCommand Start() => new(1, "startJob", Guid.NewGuid(), id, Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), 1, clock.UtcNow, clock.UtcNow.AddMinutes(1),
        [new(1, "Primary", "fermentation", 20, 0.3m, "auto", "fromStageStart", 600, 0, null, Guid.NewGuid())]);

    ControlCommand Control(string type, Guid job) => new(1, type, Guid.NewGuid(), id,
        clock.UtcNow, clock.UtcNow.AddMinutes(1), job);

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
