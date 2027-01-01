using BrewIoT.Device.Core;

namespace BrewIoT.Device.Simulator;

// Driven by elapsed simulated time even if the controller receives no further ticks.
public sealed class SimulatedWatchdog(SimulationClock clock) : IControlWatchdog
{
    TimeSpan timeout, fed;
    Action? callback;

    public void Arm(TimeSpan timeout, Action expired)
    {
        if (timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout));
        Disarm();
        this.timeout = timeout;
        callback = expired;
        fed = clock.MonotonicElapsed;
        clock.Advanced += Check;
    }

    public void Feed(TimeSpan validFor)
    {
        if (callback == null) throw new InvalidOperationException("Watchdog is not armed.");
        if (validFor <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(validFor));
        Check();
        if (callback == null) return;
        timeout = validFor;
        fed = clock.MonotonicElapsed;
    }

    void Check()
    {
        if (clock.MonotonicElapsed - fed < timeout) return;
        var expired = callback;
        Disarm();
        expired?.Invoke();
    }

    public void Disarm()
    {
        clock.Advanced -= Check;
        callback = null;
    }
}
