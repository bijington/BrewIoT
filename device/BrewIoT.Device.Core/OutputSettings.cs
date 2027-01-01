using System;

namespace BrewIoT.Device.Core
{
    public enum OutputMode { Disabled, Pwm, TimeProportional, OnOff }

    // OnOff uses hysteresis. Both proportional modes use PID.
    public sealed class OutputSettings
    {
        public OutputMode Mode { get; set; }
        public double DifferentialC { get; set; }
        public double Kp { get; set; }
        public double Ki { get; set; }
        public double Kd { get; set; }
        public int WindowSeconds { get; set; }
        public bool Compressor { get; set; }

        internal ITemperatureRegulator? Create(bool heating)
        {
            if (Compressor && (heating || Mode != OutputMode.OnOff))
                throw new ArgumentException("Compressors require on/off cooling.");
            if (Mode == OutputMode.TimeProportional ? WindowSeconds <= 0 : WindowSeconds != 0)
                throw new ArgumentException("Only time-proportional output requires a positive window.");
            if (Mode == OutputMode.Disabled || Mode == OutputMode.OnOff)
            {
                if (Kp != 0 || Ki != 0 || Kd != 0 || (Mode == OutputMode.Disabled && DifferentialC != 0))
                    throw new ArgumentException("Unexpected tuning for this output mode.");
                return Mode == OutputMode.Disabled ? null : new HysteresisRegulator(DifferentialC);
            }
            if ((Mode != OutputMode.Pwm && Mode != OutputMode.TimeProportional) ||
                DifferentialC != 0 || !double.IsFinite(Kp) || Kp <= 0 ||
                !double.IsFinite(Ki) || Ki < 0 || !double.IsFinite(Kd) || Kd < 0)
                throw new ArgumentException("PID requires finite Kp > 0 and Ki, Kd >= 0.");
            return new PidRegulator(Kp, Ki, Kd, TimeSpan.FromSeconds(WindowSeconds));
        }
    }

    public sealed class DirectionalRegulator : ITemperatureRegulator
    {
        readonly ITemperatureRegulator? heat, cool;

        public DirectionalRegulator(OutputSettings heating, OutputSettings cooling)
        {
            heat = heating.Create(true);
            cool = cooling.Create(false);
        }

        public ThermalDemand Calculate(TemperatureSample sample, double targetCelsius, TimeSpan now)
        {
            if (!double.IsFinite(sample.Celsius) || !double.IsFinite(targetCelsius))
                throw new ArgumentException("Finite temperatures required.");
            if (sample.Celsius >= targetCelsius) heat?.Reset();
            if (sample.Celsius <= targetCelsius) cool?.Reset();
            if (sample.Celsius == targetCelsius) return default;
            var active = sample.Celsius < targetCelsius ? heat : cool;
            return active?.Calculate(sample, targetCelsius, now) ?? default;
        }

        public void Reset()
        {
            heat?.Reset();
            cool?.Reset();
        }
    }

    internal sealed class PidRegulator : ITemperatureRegulator
    {
        readonly double kp, ki, kd;
        TemperatureSample? previous;
        double integral, derivative;
        readonly TimeSpan window;
        TimeSpan? windowStart;
        double duty;

        internal PidRegulator(double kp, double ki, double kd, TimeSpan window)
        {
            this.kp = kp;
            this.ki = ki;
            this.kd = kd;
            this.window = window;
        }

        public ThermalDemand Calculate(TemperatureSample sample, double targetCelsius, TimeSpan now)
        {
            var error = targetCelsius - sample.Celsius;
            var proportional = kp * error;
            if (previous is TemperatureSample last)
            {
                var seconds = (sample.SampledAt - last.SampledAt).TotalSeconds;
                if (seconds < 0) throw new ArgumentException("Sample time regressed.");
                if (seconds > 0)
                {
                    // Differentiate measurement to avoid a kick when the target changes.
                    derivative = -kd * (sample.Celsius - last.Celsius) / seconds;
                    var headroom = Math.Max(0, 1 - Math.Abs(proportional));
                    integral = Math.Clamp(integral + ki * error * seconds, -headroom, headroom);
                }
            }
            previous = sample;
            var result = proportional + integral + derivative;
            if (!double.IsFinite(result)) throw new ArithmeticException("Non-finite PID output.");
            // A derivative correction can stop the active direction, never start the other one.
            var fraction = error > 0 ? Math.Clamp(result, 0, 1) : Math.Clamp(result, -1, 0);
            if (window == TimeSpan.Zero) return new ThermalDemand((decimal)fraction);

            // Latch once per window to prevent additional starts when the demand varies.
            if (!windowStart.HasValue || now - windowStart.Value >= window)
            {
                windowStart = now;
                duty = fraction;
            }
            return (now - windowStart.Value).TotalSeconds < Math.Abs(duty) * window.TotalSeconds
                ? new ThermalDemand(Math.Sign(duty)) : default;
        }

        public void Reset()
        {
            previous = null;
            integral = derivative = duty = 0;
            windowStart = null;
        }
    }
}
