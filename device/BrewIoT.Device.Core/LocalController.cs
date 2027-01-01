using System;

namespace BrewIoT.Device.Core
{
    public enum RegulationMode { Auto, Heat, Cool }

    [Flags]
    public enum ControlFault
    {
        None = 0, LocalStop = 1, InvalidSample = 2, TemperatureLimit = 4, InvalidTarget = 8,
        Watchdog = 16, Clock = 32, Driver = 64, StopFailed = 128
    }

    public sealed class LocalController : ISafetyPolicy
    {
        readonly object gate = new object();
        readonly IClock clock;
        readonly ITemperatureSensor sensor;
        readonly IThermalOutput output;
        readonly ITemperatureRegulator regulator;
        readonly IControlWatchdog watchdog;
        readonly ControlLimits limits;
        TimeSpan changed, lastTick;
        TemperatureSample? lastSample;
        long generation;
        RegulationMode mode;
        public ControlLimits Limits => limits;
        public IClock Clock => clock;
        public TemperatureSample? LastValidatedSample { get { lock (gate) return lastSample; } }
        bool enabled;
        ControlFault fault;
        ThermalDemand demand;
        Exception? error;

        public ControlFault Fault { get { lock (gate) return fault; } }
        public Exception? LastError { get { lock (gate) return error; } }
        public bool Enabled { get { lock (gate) return enabled; } }
        public ThermalDemand Demand { get { lock (gate) return demand; } }

        public LocalController(IClock clock, ITemperatureSensor sensor, IThermalOutput output,
            ITemperatureRegulator regulator, IControlWatchdog watchdog, ControlLimits limits)
        {
            this.clock = clock;
            this.sensor = sensor;
            this.output = output;
            this.regulator = regulator;
            this.watchdog = watchdog;
            this.limits = limits;
            ShutDown(ControlFault.None);
        }

        public bool Start(double targetC, RegulationMode mode = RegulationMode.Auto)
        {
            lock (gate)
            {
                if (enabled || fault != ControlFault.None) return false;
                try
                {
                    if (!Enum.IsDefined(typeof(RegulationMode), mode)) return ShutDown(ControlFault.InvalidTarget);
                    this.mode = mode;
                    lastTick = clock.MonotonicElapsed;
                    if (lastTick < changed) return ShutDown(ControlFault.Clock);
                    enabled = true;
                    var run = ++generation;
                    watchdog.Arm(limits.WatchdogTimeout, () => Expired(run));
                    return Tick(targetC);
                }
                catch (Exception ex) { return ShutDown(ControlFault.Driver, ex); }
            }
        }

        void Expired(long run)
        {
            lock (gate)
                if (enabled && run == generation) ShutDown(ControlFault.Watchdog);
        }

        ControlFault Validate(TemperatureSample? sample, TimeSpan now)
        {
            if (!sample.HasValue) return ControlFault.InvalidSample;
            var s = sample.Value;
            if (!double.IsFinite(s.Celsius) || s.SampledAt < TimeSpan.Zero || s.SampledAt > now ||
                s.SampledAt < lastSample?.SampledAt || now - s.SampledAt >= limits.SampleLifetime)
                return ControlFault.InvalidSample;
            return limits.InRange(s.Celsius) ? ControlFault.None : ControlFault.TemperatureLimit;
        }

        public bool CanRegulate(TemperatureSample? sample, TimeSpan now)
        {
            lock (gate) return enabled && fault == ControlFault.None && Validate(sample, now) == ControlFault.None;
        }

        public bool Tick(double targetC)
        {
            lock (gate)
            {
                if (!enabled) return false;
                try
                {
                    if (!limits.InRange(targetC)) return ShutDown(ControlFault.InvalidTarget);
                    if (!sensor.TryReadLatest(out var sample)) return ShutDown(ControlFault.InvalidSample);
                    var now = clock.MonotonicElapsed;
                    if (now < lastTick) return ShutDown(ControlFault.Clock);
                    if (now - lastTick >= limits.WatchdogTimeout) return ShutDown(ControlFault.Watchdog);
                    var invalid = Validate(sample, now);
                    if (invalid != ControlFault.None) return ShutDown(invalid);
                    lastSample = sample;
                    var requested = regulator.Calculate(sample, targetC, now).SignedFraction;
                    // A slow or reentrant adapter may have consumed the remaining deadline.
                    if (!enabled) return false;
                    var after = clock.MonotonicElapsed;
                    if (after < now) return ShutDown(ControlFault.Clock);
                    if (after - lastTick >= limits.WatchdogTimeout) return ShutDown(ControlFault.Watchdog);
                    if (after - sample.SampledAt >= limits.SampleLifetime) return ShutDown(ControlFault.InvalidSample);
                    now = after;
                    var remaining = limits.SampleLifetime - (now - sample.SampledAt);
                    watchdog.Feed(remaining < limits.WatchdogTimeout ? remaining : limits.WatchdogTimeout);
                    if (!enabled) return false;
                    var next = Math.Clamp(requested, mode == RegulationMode.Heat ? 0 : -limits.CoolLimit,
                        mode == RegulationMode.Cool ? 0 : limits.HeatLimit);
                    var previous = demand.SignedFraction;
                    if (previous == 0 && now - changed < limits.MinimumOff) next = 0;
                    if (previous != 0 && Math.Sign(previous) != Math.Sign(next))
                    {
                        // A reversal always passes through stopped. Only normal cycling observes minimum on.
                        next = next == 0 && now - changed < limits.MinimumOn ? previous : 0;
                    }
                    if (next != previous)
                    {
                        if (next == 0) output.Stop();
                        else output.Apply(new ThermalDemand(next));
                        if (!enabled) return ShutDown(ControlFault.Driver);
                        if (previous == 0 || next == 0) changed = now;
                        demand = new ThermalDemand(next);
                    }
                    lastTick = now;
                    return enabled;
                }
                catch (Exception ex) { return ShutDown(ControlFault.Driver, ex); }
            }
        }

        // Normal pause, cancellation and completion. Local stop requires explicit acknowledgement.
        public void Disable() { lock (gate) ShutDown(ControlFault.None); }
        // Restore through the same latch as a live trip. Never clear a fault detected during boot.
        public void RestoreFault(ControlFault previous)
        {
            lock (gate)
                if (previous != ControlFault.None) ShutDown(previous);
        }

        public void Stop() { lock (gate) ShutDown(ControlFault.LocalStop); }

        // Remote acknowledgement may only clear recoverable sensor faults.
        // Never energise a load to test preflight.
        public bool TryRecover()
        {
            lock (gate)
            {
                if (enabled || (fault & ~(ControlFault.InvalidSample | ControlFault.TemperatureLimit)) != 0)
                    return false;
                try
                {
                    if (!sensor.TryReadLatest(out var sample) || Validate(sample, clock.MonotonicElapsed) != ControlFault.None)
                        return false;
                    if (fault != ControlFault.None) return ResetFault();
                    ShutDown(ControlFault.None);
                    return fault == ControlFault.None;
                }
                catch (Exception ex) { return ShutDown(ControlFault.Driver, ex); }
            }
        }

        public bool ResetFault()
        {
            lock (gate)
            {
                if (enabled || fault == ControlFault.None) return false;
                var previous = fault;
                fault = ControlFault.None;
                error = null;
                ShutDown(ControlFault.None);
                if (fault != ControlFault.None) fault |= previous;
                return fault == ControlFault.None;
            }
        }

        bool ShutDown(ControlFault cause, Exception? exception = null)
        {
            enabled = false;
            fault |= cause;
            error = exception ?? error;
            demand = default;
            lastSample = null;
            try { output.Stop(); }
            catch (Exception ex)
            {
                fault |= ControlFault.StopFailed;
                error = ex;
                // Leave any armed independent cut-out in place when off cannot be confirmed.
                return false;
            }
            try
            {
                watchdog.Disarm();
                regulator.Reset();
                changed = clock.MonotonicElapsed;
            }
            catch (Exception ex)
            {
                fault |= ControlFault.Driver;
                error = ex;
            }
            return false;
        }
    }
}
