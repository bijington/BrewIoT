using System;

namespace BrewIoT.Device.Core
{
    public sealed class ControlLimits
    {
        public double MinimumC { get; }
        public double MaximumC { get; }
        public TimeSpan SampleLifetime { get; }
        public TimeSpan WatchdogTimeout { get; }
        public TimeSpan MinimumOn { get; }
        public TimeSpan MinimumOff { get; }
        public decimal HeatLimit { get; }
        public decimal CoolLimit { get; }

        public ControlLimits(double minimumC, double maximumC, TimeSpan sampleLifetime,
            TimeSpan watchdogTimeout, TimeSpan minimumOn, TimeSpan minimumOff,
            decimal heatLimit, decimal coolLimit)
        {
            if (!double.IsFinite(minimumC) || !double.IsFinite(maximumC) || minimumC >= maximumC)
                throw new ArgumentException("Finite, increasing temperature limits required.");
            if (sampleLifetime <= TimeSpan.Zero || watchdogTimeout <= TimeSpan.Zero ||
                minimumOn < TimeSpan.Zero || minimumOff < TimeSpan.Zero)
                throw new ArgumentException("Invalid control timing.");
            if (heatLimit < 0 || heatLimit > 1 || coolLimit < 0 || coolLimit > 1)
                throw new ArgumentException("Output limits must be fractions.");
            MinimumC = minimumC;
            MaximumC = maximumC;
            SampleLifetime = sampleLifetime;
            WatchdogTimeout = watchdogTimeout;
            MinimumOn = minimumOn;
            MinimumOff = minimumOff;
            HeatLimit = heatLimit;
            CoolLimit = coolLimit;
        }

        internal bool InRange(double celsius) => celsius > MinimumC && celsius < MaximumC;
    }

    // Signed on/off control with hysteresis. This never generates a PWM waveform.
    public sealed class HysteresisRegulator : ITemperatureRegulator
    {
        readonly double bandC;
        decimal direction;

        public HysteresisRegulator(double bandC)
        {
            if (!double.IsFinite(bandC) || bandC <= 0) throw new ArgumentOutOfRangeException(nameof(bandC));
            this.bandC = bandC;
        }

        public ThermalDemand Calculate(TemperatureSample sample, double targetCelsius, TimeSpan now)
        {
            if (!double.IsFinite(sample.Celsius) || !double.IsFinite(targetCelsius))
                throw new ArgumentException("Finite temperatures required.");
            var error = targetCelsius - sample.Celsius;
            if (error >= bandC) direction = 1;
            else if (error <= -bandC) direction = -1;
            else if (Math.Sign(error) != Math.Sign(direction)) direction = 0;
            return new ThermalDemand(direction);
        }

        public void Reset() => direction = 0;
    }
}
