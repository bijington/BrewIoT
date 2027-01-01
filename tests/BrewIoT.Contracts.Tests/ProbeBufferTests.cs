using BrewIoT.Device.Core;
using BrewIoT.Device.Runtime;
using BrewIoT.Device.Simulator;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class ProbeBufferTests
{
    [Fact]
    public void OffsetPreservesAcquisitionTimeAndDoesNotAccumulate()
    {
        var probe = new ProbeBuffer(-0.25);
        Assert.False(probe.TryReadLatest(out _));
        var stamp = TimeSpan.FromSeconds(3);
        probe.Capture(() => new TemperatureSample(21, stamp));
        for (var i = 0; i < 2; i++)
        {
            Assert.True(probe.TryReadLatest(out var reading));
            Assert.Equal(20.75, reading.Celsius);
            Assert.Equal(stamp, reading.SampledAt);
        }
    }

    [Fact]
    public void InvalidConversionClearsPreviousValueAndPropagatesErrors()
    {
        var probe = new ProbeBuffer(0);
        foreach (double? raw in new double?[] { null, double.NaN, double.PositiveInfinity })
        {
            probe.Capture(() => new TemperatureSample(18, default));
            probe.Capture(() => raw.HasValue ? new TemperatureSample(raw.Value, default) : null);
            Assert.False(probe.TryReadLatest(out _));
        }
        probe.Capture(() => new TemperatureSample(18, default));
        Assert.Throws<IOException>(() => probe.Capture(() => throw new IOException()));
        Assert.False(probe.TryReadLatest(out _));
    }

    [Fact]
    public void WatchdogExpiresWhileNextConversionIsStillPending()
    {
        var clock = new SimulationClock(DateTimeOffset.UnixEpoch);
        var plant = new ThermalPlant(clock);
        var probe = new ProbeBuffer(0);
        var controller = new LocalController(clock, probe, plant, new HysteresisRegulator(0.2),
            new SimulatedWatchdog(clock), new ControlLimits(0, 30, TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(10), TimeSpan.Zero, TimeSpan.Zero, 1, 1));
        probe.Capture(() => new TemperatureSample(18, clock.MonotonicElapsed));
        Assert.True(controller.Start(20));
        probe.Capture(() =>
        {
            clock.Advance(TimeSpan.FromSeconds(4));
            Assert.True(controller.Tick(20));
            Assert.True(plant.Demand.FanRequested);
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.False(plant.Demand.FanRequested);
            return new TemperatureSample(18, clock.MonotonicElapsed);
        });
        Assert.True(controller.Fault.HasFlag(ControlFault.Watchdog));
        Assert.False(controller.Tick(20));
        Assert.False(plant.Demand.FanRequested);
    }

    [Theory]
    [InlineData(true, ControlFault.InvalidSample)]
    [InlineData(false, ControlFault.TemperatureLimit)]
    public void InvalidOrOverLimitReadingStopsHeatAndFan(bool missing, ControlFault fault)
    {
        var clock = new SimulationClock(DateTimeOffset.UnixEpoch);
        var plant = new ThermalPlant(clock);
        var probe = new ProbeBuffer(1);
        var controller = new LocalController(clock, probe, plant, new HysteresisRegulator(0.2),
            new SimulatedWatchdog(clock), new ControlLimits(0, 30, TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(10), TimeSpan.Zero, TimeSpan.Zero, 1, 1));
        probe.Capture(() => new TemperatureSample(18, clock.MonotonicElapsed));
        Assert.True(controller.Start(20));
        Assert.True(plant.Demand.FanRequested);
        probe.Capture(() => missing ? null : new TemperatureSample(29, clock.MonotonicElapsed));
        Assert.False(controller.Tick(20));
        Assert.Equal(fault, controller.Fault);
        Assert.False(plant.Demand.FanRequested);
    }
}
