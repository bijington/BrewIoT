using BrewIoT.Device.Core;
using BrewIoT.Device.Simulator;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class LocalControllerTests
{
    static TimeSpan Seconds(int n) => TimeSpan.FromSeconds(n);

    // Test fixtures only. No equipment defaults are supplied by the runtime.
    static ControlLimits Limits(int off = 0, decimal heat = 0.6m, decimal cool = 0.4m) =>
        new(0, 35, Seconds(4), Seconds(6), Seconds(2), Seconds(off), heat, cool);

    sealed class Rig : IThermalOutput, ITemperatureSensor
    {
        public readonly SimulationClock Clock = new(DateTimeOffset.UnixEpoch);
        public readonly LocalController Control;
        public readonly List<decimal> History = [];
        public double Celsius = 19;
        public TimeSpan? Stamp;
        public bool FailApply, FailStop;

        public Rig(ControlLimits? limits = null, ITemperatureRegulator? regulator = null)
        {
            Control = new(Clock, this, this, regulator ?? new HysteresisRegulator(0.5),
                new SimulatedWatchdog(Clock), limits ?? Limits());
        }

        public bool TryReadLatest(out TemperatureSample sample)
        {
            sample = new(Celsius, Stamp ?? Clock.MonotonicElapsed);
            return true;
        }

        public void Stop()
        {
            if (FailStop) throw new IOException("Stop failed");
            History.Add(0);
        }

        public void Apply(ThermalDemand demand)
        {
            History.Add(demand.SignedFraction);
            if (FailApply) throw new IOException("Write failed");
        }
    }

    [Fact]
    public void CirculationFanFollowsHeatAndCoolThroughInterlocksAndFaults()
    {
        var r = new Rig(Limits(off: 1));
        Assert.True(r.Control.Start(20));
        Assert.False(r.Control.Demand.FanRequested);
        r.Clock.Advance(Seconds(1));
        r.Control.Tick(20);
        Assert.True(r.Control.Demand.FanRequested);
        r.Celsius = 21;
        r.Clock.Advance(Seconds(2));
        r.Control.Tick(20);
        Assert.False(r.Control.Demand.FanRequested);
        r.Clock.Advance(Seconds(1));
        r.Control.Tick(20);
        Assert.True(r.Control.Demand.FanRequested);
        r.Celsius = double.NaN;
        Assert.False(r.Control.Tick(20));
        Assert.False(r.Control.Demand.FanRequested);
    }

    [Fact]
    public void BootDwellDeadbandAndReversalAreMutuallyExclusive()
    {
        var r = new Rig(Limits(off: 2));
        Assert.Equal(new decimal[] { 0 }, r.History);
        Assert.False(r.Control.Tick(22));
        Assert.True(r.Control.Start(20));
        Assert.Equal(0, r.Control.Demand.SignedFraction);
        r.Clock.Advance(Seconds(2));
        Assert.True(r.Control.Tick(20));
        r.Celsius = 20;
        r.Clock.Advance(Seconds(1));
        r.Control.Tick(20);
        Assert.Equal(0.6m, r.Control.Demand.SignedFraction);
        r.Clock.Advance(Seconds(1));
        r.Control.Tick(20);
        r.Celsius = 20.2;
        r.Clock.Advance(Seconds(2));
        r.Control.Tick(20);
        Assert.Equal(0, r.Control.Demand.SignedFraction);
        r.Celsius = 21;
        r.Control.Tick(20);
        r.Clock.Advance(Seconds(3));
        r.Control.Tick(23);
        Assert.Equal(0, r.Control.Demand.SignedFraction);
        r.Clock.Advance(Seconds(2));
        r.Control.Tick(23);
        r.Control.Disable();
        Assert.Equal(new decimal[] { 0, 0.6m, 0, -0.4m, 0, 0.6m, 0 }, r.History);
        Assert.False(r.Control.Enabled);
        Assert.Equal(ControlFault.None, r.Control.Fault);
    }

    [Fact]
    public void StopOverridesMinimumOnAndRequiresSeparateResetAndStart()
    {
        var r = new Rig();
        Assert.True(r.Control.Start(23));
        r.Control.Stop();
        Assert.Equal(ControlFault.LocalStop, r.Control.Fault);
        Assert.False(r.Control.Tick(15));
        Assert.False(r.Control.Start(15));
        Assert.Equal(0, r.History.Last());
        Assert.True(r.Control.ResetFault());
        Assert.False(r.Control.Tick(15));
        Assert.Equal(0, r.History.Last());
        Assert.True(r.Control.Start(15));
        Assert.Equal(-0.4m, r.History.Last());
    }

    [Theory]
    [InlineData(SensorFailure.Frozen, ControlFault.Watchdog)]
    [InlineData(SensorFailure.NonFinite, ControlFault.InvalidSample)]
    [InlineData(SensorFailure.Missing, ControlFault.InvalidSample)]
    [InlineData(SensorFailure.Exception, ControlFault.Driver)]
    public void ProbeFailureShutsDownPlantAndLatches(SensorFailure failure, ControlFault expected)
    {
        var clock = new SimulationClock(DateTimeOffset.UnixEpoch);
        var plant = new ThermalPlant(clock);
        var controller = new LocalController(clock, plant, plant, new HysteresisRegulator(0.5),
            new SimulatedWatchdog(clock), Limits());
        Assert.True(controller.Start(24));
        Assert.True(plant.Demand.SignedFraction > 0);
        plant.Failure = failure;
        clock.Advance(Seconds(3));
        if (failure == SensorFailure.Frozen)
        {
            Assert.True(controller.Tick(24));
            clock.Advance(Seconds(1));
            Assert.True(controller.Fault.HasFlag(ControlFault.Watchdog));
        }
        Assert.False(controller.Tick(24));
        Assert.Equal(expected, controller.Fault);
        plant.Failure = SensorFailure.None;
        Assert.False(controller.Start(24));
        Assert.Equal(0, plant.Demand.SignedFraction);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(35)]
    [InlineData(100)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.NaN)]
    public void InvalidTargetsAndReadingsOverrideActiveOutput(double invalid)
    {
        var r = new Rig();
        Assert.True(r.Control.Start(23));
        Assert.False(r.Control.Tick(invalid));
        Assert.Equal(ControlFault.InvalidTarget, r.Control.Fault);
        Assert.Equal(0, r.History.Last());
        Assert.True(r.Control.ResetFault());
        Assert.True(r.Control.Start(23));
        r.Celsius = invalid;
        Assert.False(r.Control.Tick(23));
        Assert.Equal(double.IsFinite(invalid) ? ControlFault.TemperatureLimit : ControlFault.InvalidSample, r.Control.Fault);
        Assert.Equal(0, r.History.Last());
    }

    [Fact]
    public void RejectsFutureAndRegressingSampleTimes()
    {
        var r = new Rig { Stamp = Seconds(1) };
        Assert.False(r.Control.Start(23));
        Assert.True(r.Control.ResetFault());
        r.Clock.Advance(Seconds(2));
        Assert.True(r.Control.Start(23));
        r.Stamp = Seconds(0);
        Assert.False(r.Control.Tick(23));
        Assert.Equal(ControlFault.InvalidSample, r.Control.Fault);
        Assert.Equal(0, r.History.Last());
    }

    [Fact]
    public void WatchdogStopsEvenWithoutAnotherControllerTick()
    {
        var r = new Rig(new ControlLimits(0, 35, Seconds(10), Seconds(6), Seconds(1), Seconds(0), 1, 1));
        r.Control.Start(23);
        r.Clock.Advance(Seconds(3));
        r.Control.Tick(23);
        r.Clock.Advance(Seconds(5));
        Assert.True(r.Control.Enabled);
        r.Clock.Advance(Seconds(1));
        Assert.Equal(ControlFault.Watchdog, r.Control.Fault);
        Assert.Equal(0, r.History.Last());
        Assert.False(r.Control.Start(23));
    }

    [Fact]
    public void NearExpiryCannotExtendDemandPastSampleLifetime()
    {
        var r = new Rig { Stamp = Seconds(0) };
        r.Clock.Advance(Seconds(3));
        Assert.True(r.Control.Start(23));
        Assert.Equal(0.6m, r.History.Last());
        r.Clock.Advance(Seconds(1));
        Assert.Equal(0, r.History.Last());
        Assert.Equal(ControlFault.Watchdog, r.Control.Fault);
        Assert.False(r.Control.Start(23));
        Assert.True(r.Control.ResetFault());
        Assert.False(r.Control.Start(23));
        Assert.Equal(ControlFault.InvalidSample, r.Control.Fault);
    }

    [Fact]
    public void FailedWriteAttemptsStopAndFailedStopRemainsVisible()
    {
        var r = new Rig { FailApply = true };
        Assert.False(r.Control.Start(23));
        Assert.IsType<IOException>(r.Control.LastError);
        Assert.Equal(0, r.History.Last());
        r.FailApply = false;
        Assert.True(r.Control.ResetFault());
        Assert.True(r.Control.Start(23));
        r.FailStop = true;
        r.Control.Stop();
        Assert.True(r.Control.Fault.HasFlag(ControlFault.StopFailed));
        Assert.False(r.Control.ResetFault());
        Assert.False(r.Control.Start(23));
        r.FailStop = false;
        Assert.True(r.Control.ResetFault());
        Assert.Equal(0, r.History.Last());
    }

    [Fact]
    public void DisabledDirectionsAndInvalidConfigurationCannotDrive()
    {
        var r = new Rig(Limits(heat: 0, cool: 0));
        r.Control.Start(25);
        r.Control.Tick(12);
        Assert.Equal(new decimal[] { 0 }, r.History);
        Assert.Throws<ArgumentException>(() => Limits(heat: 1.1m));
        Assert.Throws<ArgumentException>(() => Limits(off: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HysteresisRegulator(double.NaN));
    }
}
