using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Core;

namespace BrewIoT.Device.Simulator;

// Single-threaded harness. The output is always a private software model, never a hardware adapter.
public sealed class SimulatedDevice
{
    readonly Guid id;
    readonly Guid boot = Guid.NewGuid();
    readonly SimulationClock clock;
    readonly ThermalPlant plant;
    HeartbeatChallenge heartbeat;
    long sequence;

    public SimulatedLink Link { get; } = new();
    public IClock Clock => clock;
    public SensorFailure Failure { get => plant.Failure; set => plant.Failure = value; }

    public SimulatedDevice(Guid deviceId, DateTimeOffset start)
    {
        if (deviceId == Guid.Empty) throw new ArgumentException("Provision a simulator ID.", nameof(deviceId));
        id = deviceId;
        clock = new(start);
        plant = new(clock);
        heartbeat = new(id, boot, clock);
        Announce();
    }

    void Announce()
    {
        Link.TryPublish(new Availability(1, id, boot, heartbeat.SessionId, true));
        Link.TryPublish(new Capabilities(1, id, "Simulator", "1.0", 1, true, true, -5, 40));
        Report();
    }

    public void Reconnect()
    {
        Link.Disconnect();
        Link.Connect();
        heartbeat = new(id, boot, clock);
        Announce();
    }

    // Advance simulated time immediately. No timers, sleeps or background tasks.
    public void Step(TimeSpan elapsed, ThermalDemand demand = default)
    {
        if (elapsed <= TimeSpan.Zero || elapsed > DateTimeOffset.MaxValue - clock.UtcNow)
            throw new ArgumentOutOfRangeException(nameof(elapsed));
        plant.Apply(Failure == SensorFailure.None ? demand : default);
        clock.Advance(elapsed);
        Report();
    }

    void Report()
    {
        var now = clock.UtcNow;
        decimal? liquid = null;
        try
        {
            if (plant.TryReadLatest(out var sample) && double.IsFinite(sample.Celsius) &&
                sample.SampledAt == clock.MonotonicElapsed && Failure == SensorFailure.None)
                liquid = decimal.Round((decimal)sample.Celsius, 3);
        }
        catch (IOException) when (Failure == SensorFailure.Exception)
        {
            // Injected I/O failure is surfaced as an unavailable probe.
        }
        if (liquid == null) plant.Stop();
        var output = (int)decimal.Round(plant.Demand.SignedFraction * 10000m);
        var faults = liquid == null ? 1L : 0L;
        sequence++;
        Link.TryPublish(heartbeat.Next());
        Link.TryPublish(new DeviceState(1, id, boot, Guid.NewGuid(), sequence, now,
            faults == 0 ? "idle" : "faulted", null, null, null, 0, faults));
        Link.TryPublish(new Telemetry(1, id, boot, sequence, now, null, null, liquid,
            (decimal)plant.AmbientC, null, Math.Max(output, 0), Math.Max(-output, 0), faults));
    }
}
