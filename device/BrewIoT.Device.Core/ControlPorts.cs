using System;

namespace BrewIoT.Device.Core
{
    public interface IClock
    {
        DateTimeOffset UtcNow { get; }
        TimeSpan MonotonicElapsed { get; }
    }

    public readonly struct TemperatureSample
    {
        public TemperatureSample(double celsius, TimeSpan sampledAt)
        {
            Celsius = celsius;
            SampledAt = sampledAt;
        }

        public double Celsius { get; }
        public TimeSpan SampledAt { get; }
    }

    public interface ITemperatureSensor
    {
        // Non-blocking. SampledAt uses the same monotonic clock as the regulator.
        bool TryReadLatest(out TemperatureSample sample);
    }

    public interface IThermalOutput
    {
        // One local demand, never two independent relay settings. Hardware enforces timing.
        void Apply(ThermalDemand demand);
        void Stop();
    }

    public readonly struct ThermalDemand
    {
        public ThermalDemand(decimal signedFraction)
        {
            if (signedFraction < -1m || signedFraction > 1m)
                throw new ArgumentOutOfRangeException(nameof(signedFraction));

            SignedFraction = signedFraction;
        }

        // Negative requests cooling, positive requests heating. Default is zero.
        public decimal SignedFraction { get; }

        // Chamber circulation follows the final demand, including interlock stops.
        public bool FanRequested => SignedFraction != 0;
    }
}
