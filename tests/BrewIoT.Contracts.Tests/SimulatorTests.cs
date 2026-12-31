using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Core;
using BrewIoT.Device.Simulator;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class SimulatorTests
{
    static SimulatedDevice Create() => new(Guid.NewGuid(), DateTimeOffset.UnixEpoch);

    static List<IDeviceMessage> Drain(SimulatedDevice device)
    {
        var reports = new List<IDeviceMessage>();
        while (device.Link.TryRead(out var report))
        {
            MqttWire.Encode(report);
            reports.Add(report);
        }
        return reports;
    }

    [Fact]
    public void ModelIntegratesElapsedTimeAtPreviousDemand()
    {
        var clock = new SimulationClock(DateTimeOffset.UnixEpoch);
        var plant = new ThermalPlant(clock, 20, 20);
        Assert.Equal(default, plant.Demand);
        plant.Apply(new ThermalDemand(1));
        clock.Advance(TimeSpan.FromHours(4));
        plant.Stop();
        var expected = 20 + 12 * (1 - Math.Exp(-1));
        Assert.Equal(expected, plant.LiquidC, 10);
        clock.Advance(TimeSpan.FromHours(4));
        Assert.True(plant.TryReadLatest(out var sample));
        Assert.Equal(20 + (expected - 20) / Math.E, sample.Celsius, 10);
        Assert.Equal(TimeSpan.FromHours(8), sample.SampledAt);
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(TimeSpan.FromTicks(-1)));
        Assert.Equal(DateTimeOffset.UnixEpoch.AddHours(8), clock.UtcNow);
    }

    [Fact]
    public void AdvancingInSmallerStepsGivesSameTemperature()
    {
        var a = Create();
        var b = Create();
        var cool = new ThermalDemand(-0.75m);
        a.Step(TimeSpan.FromHours(1), cool);
        for (var i = 0; i < 12; i++) b.Step(TimeSpan.FromMinutes(5), cool);
        var one = Drain(a).OfType<Telemetry>().Last();
        var many = Drain(b).OfType<Telemetry>().Last();
        Assert.Equal(one.LiquidC, many.LiquidC);
        Assert.True(one.LiquidC < 19);
        Assert.Equal(7500, one.CoolingTenThousandths);
        Assert.Equal(0, one.HeatingTenThousandths);
        Assert.Equal(one.SampledUtc, many.SampledUtc);
    }

    [Theory]
    [InlineData(SensorFailure.Frozen)]
    [InlineData(SensorFailure.NonFinite)]
    [InlineData(SensorFailure.Exception)]
    [InlineData(SensorFailure.Missing)]
    public void UnavailableProbeNeverReportsAFreshValueOrDemand(SensorFailure failure)
    {
        var device = Create();
        Drain(device);
        device.Failure = failure;
        device.Step(TimeSpan.FromSeconds(10), new ThermalDemand(1));
        var reports = Drain(device);
        Assert.Equal("faulted", reports.OfType<DeviceState>().Single().Status);
        var reading = reports.OfType<Telemetry>().Single();
        Assert.Null(reading.LiquidC);
        Assert.NotEqual(0, reading.FaultFlags);
        Assert.Equal(0, reading.HeatingTenThousandths);
        Assert.Equal(0, reading.CoolingTenThousandths);
    }

    [Fact]
    public void FrozenProbePreservesTheOriginalTimestamp()
    {
        var clock = new SimulationClock(DateTimeOffset.UnixEpoch);
        var plant = new ThermalPlant(clock);
        Assert.True(plant.TryReadLatest(out var original));
        plant.Failure = SensorFailure.Frozen;
        clock.Advance(TimeSpan.FromHours(2));
        Assert.True(plant.TryReadLatest(out var frozen));
        Assert.Equal(original, frozen);
        Assert.NotEqual(plant.LiquidC, frozen.Celsius);
    }

    [Fact]
    public void OfflineAndFullQueuesNeverBlockTimeOrReplayOldSamples()
    {
        var device = Create();
        var first = Drain(device).OfType<DeviceHeartbeat>().Single();
        device.Link.Disconnect();
        device.Step(TimeSpan.FromHours(1));
        Assert.Empty(Drain(device));
        Assert.Equal(3, device.Link.Dropped);
        device.Reconnect();
        var fresh = Drain(device);
        var next = fresh.OfType<DeviceHeartbeat>().Single();
        Assert.NotEqual(first.SessionId, next.SessionId);
        Assert.Equal(first.BootId, next.BootId);
        Assert.Equal(first.DeviceId, fresh.OfType<Capabilities>().Single().DeviceId);
        Assert.Equal(3, fresh.OfType<Telemetry>().Single().Sequence);
        for (var i = 0; i < 100; i++) device.Step(TimeSpan.FromSeconds(1));
        Assert.Equal(64, Drain(device).Count);
        Assert.Equal(239, device.Link.Dropped);
        Assert.Equal(TimeSpan.FromSeconds(3700), device.Clock.MonotonicElapsed);
    }

    [Fact]
    public async Task CheckpointFailurePreservesPreviousCopy()
    {
        var store = new MemoryStateStore();
        var bytes = new byte[] { 42 };
        await store.ReplaceAsync(bytes, default);
        bytes[0] = 1;
        store.FailWrites = true;
        await Assert.ThrowsAsync<IOException>(() => store.ReplaceAsync(bytes, default));
        var loaded = await store.LoadAsync(default);
        Assert.Equal(42, loaded![0]);
        loaded[0] = 3;
        Assert.Equal(42, (await store.LoadAsync(default))![0]);
    }
}
