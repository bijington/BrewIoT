using BrewIoT.Device.Core;

namespace BrewIoT.Device.Simulator;

public sealed class SimulationClock(DateTimeOffset start) : TimeProvider, IClock
{
    public DateTimeOffset UtcNow => start.ToUniversalTime() + MonotonicElapsed;
    public TimeSpan MonotonicElapsed { get; private set; }
    public override DateTimeOffset GetUtcNow() => UtcNow;
    public override long GetTimestamp() => MonotonicElapsed.Ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    internal event Action? Advanced;

    public void Advance(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero || elapsed > DateTimeOffset.MaxValue - UtcNow)
            throw new ArgumentOutOfRangeException(nameof(elapsed));
        MonotonicElapsed += elapsed;
        Advanced?.Invoke();
    }
}

public enum SensorFailure { None, Missing, Frozen, NonFinite, Exception }

// First-order heat exchange with ambient. Parameters are illustrative, never equipment settings.
public sealed class ThermalPlant : ITemperatureSensor, IThermalOutput
{
    readonly IClock clock;
    TimeSpan updated;
    TemperatureSample sample;
    public double AmbientC { get; }
    public ThermalDemand Demand { get; private set; }
    public SensorFailure Failure { get; set; }
    public double LiquidC { get; private set; }

    public ThermalPlant(IClock clock, double initialC = 19, double ambientC = 21)
    {
        if (!double.IsFinite(initialC) || initialC is < -50 or > 100)
            throw new ArgumentOutOfRangeException(nameof(initialC));
        if (!double.IsFinite(ambientC) || ambientC is < -50 or > 100)
            throw new ArgumentOutOfRangeException(nameof(ambientC));
        this.clock = clock;
        updated = clock.MonotonicElapsed;
        sample = new(initialC, updated);
        LiquidC = initialC;
        AmbientC = ambientC;
    }

    public void Update()
    {
        var now = clock.MonotonicElapsed;
        var hours = (now - updated).TotalHours;
        var equilibrium = AmbientC + 12 * (double)Demand.SignedFraction;
        LiquidC += (equilibrium - LiquidC) * (1 - Math.Exp(-hours / 4));
        updated = now;
    }

    public void Apply(ThermalDemand demand)
    {
        Update();
        Demand = demand;
    }

    public void Stop() => Apply(default);

    public bool TryReadLatest(out TemperatureSample value)
    {
        Update();
        switch (Failure)
        {
            case SensorFailure.None: sample = new(LiquidC, updated); break;
            case SensorFailure.Frozen: break;
            case SensorFailure.NonFinite: value = new(double.NaN, updated); return true;
            case SensorFailure.Exception: throw new IOException("Simulated probe failure.");
            default: value = default; return false;
        }
        value = sample;
        return true;
    }
}
