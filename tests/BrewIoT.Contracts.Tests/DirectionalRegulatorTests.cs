using BrewIoT.Device.Runtime;
using BrewIoT.Device.Core;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class DirectionalRegulatorTests
{
    static decimal Demand(DirectionalRegulator regulator, double temperature, int seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return regulator.Calculate(new TemperatureSample(temperature, time), 20, time).SignedFraction;
    }

    [Fact]
    public void MixedControlResetsAtTargetAndUsesCoolingDifferential()
    {
        var regulator = new DirectionalRegulator(
            new() { Mode = OutputMode.Pwm, Kp = 0.25, Ki = 0.125 },
            new() { Mode = OutputMode.OnOff, DifferentialC = 1 });
        Assert.Equal(0.25m, Demand(regulator, 19, 0));
        Assert.Equal(0.5m, Demand(regulator, 19, 2));
        Assert.Equal(0.5m, Demand(regulator, 19, 2));
        Assert.Equal(0, Demand(regulator, 20, 3));
        Assert.Equal(0, Demand(regulator, 20.5, 4));
        Assert.Equal(-1, Demand(regulator, 21, 5));
        Assert.Equal(-1, Demand(regulator, 20.5, 6));
        Assert.Equal(0.25m, Demand(regulator, 19, 7));
    }

    [Fact]
    public void CoolingIsBoundedAndDerivativeCannotStartHeat()
    {
        var regulator = new DirectionalRegulator(new(),
            new() { Mode = OutputMode.Pwm, Kp = 0.5, Ki = 0.25, Kd = 1 });
        Assert.Equal(0, Demand(regulator, 18, 0));
        Assert.Equal(-1, Demand(regulator, 25, 1));
        Assert.Equal(-1, Demand(regulator, 25, 10));
        Assert.Equal(0, Demand(regulator, 21, 11));
        Assert.Equal(0, Demand(regulator, 21, 11));
        regulator.Reset();
        Assert.Equal(-0.5m, Demand(regulator, 21, 12));
    }

    [Fact]
    public void WindowLatchesDutyAndStopsAtTarget()
    {
        var regulator = new DirectionalRegulator(
            new() { Mode = OutputMode.TimeProportional, WindowSeconds = 20, Kp = 0.25 }, new());
        Assert.Equal(1, Demand(regulator, 19, 0));
        Assert.Equal(0, Demand(regulator, 19, 5));
        Assert.Equal(0, Demand(regulator, 17, 6));
        Assert.Equal(1, Demand(regulator, 17, 20));
        Assert.Equal(0, Demand(regulator, 20, 21));
    }

    [Fact]
    public void InvalidCombinationsFailBeforeControlStarts()
    {
        OutputSettings[] invalid =
        [
            new() { Mode = OutputMode.Pwm, Kp = 1, Compressor = true },
            new() { Mode = OutputMode.TimeProportional, Kp = 1 },
            new() { Mode = OutputMode.Pwm, Kp = double.NaN },
            new() { Mode = OutputMode.Pwm, Kp = 1, Ki = -1 },
            new() { Mode = OutputMode.Disabled, Kd = 1 },
            new() { Mode = (OutputMode)99 }
        ];
        foreach (var settings in invalid)
            Assert.Throws<ArgumentException>(() => new DirectionalRegulator(new(), settings));
        Assert.Throws<ArgumentException>(() => new DirectionalRegulator(
            new() { Mode = OutputMode.OnOff, DifferentialC = 1, Compressor = true }, new()));
    }

    [Theory]
    [InlineData(4, 60, true)]
    [InlineData(5, 60, false)]
    [InlineData(3, 0, false)]
    public void DeploymentChecksSensorAndCompressor(int wires, int off, bool valid)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $$"""
                {
                    "Sensor": { "Probe": "Pt1000", "WireCount": {{wires}}, "ReferenceResistanceOhms": 4300,
                                "SpiBus": 0, "ChipSelect": 1, "CalibrationOffsetC": -0.1 },
                    "Heating": { "Mode": "Disabled" },
                    "Cooling": { "Mode": "OnOff", "Compressor": true, "DifferentialC": 1 },
                    "MinimumOnSeconds": 60,
                    "MinimumOffSeconds": {{off}}
                }
                """);
            if (valid) Assert.True(ControllerSettings.Load(path).Cooling.Compressor);
            else Assert.Throws<ArgumentException>(() => ControllerSettings.Load(path));
        }
        finally { File.Delete(path); }
    }
}
