using System;
using System.Threading;
using System.Threading.Tasks;

namespace BrewIoT.Device.Core
{
    // Both queues are bounded. Only a transport worker may wait on the network.
    public interface IDeviceTransport<TReport, TCommand>
    {
        bool TryPublish(TReport report);
        bool TryReceive(out TCommand command);
    }

    // Run persistence on a separate worker. A failed replacement preserves the last checkpoint.
    public interface IDeviceStateStore
    {
        Task<byte[]?> LoadAsync(CancellationToken cancellationToken);
        Task ReplaceAsync(ReadOnlyMemory<byte> checkpoint, CancellationToken cancellationToken);
    }

    // Arm and Feed must be local and non-blocking. A physical watchdog must independently
    // inhibit output on expiry, even if the controller is unable to run its callback.
    public interface IControlWatchdog
    {
        void Arm(TimeSpan timeout, Action expired);
        // Replace the deadline, never extending beyond the last valid sample.
        void Feed(TimeSpan validFor);
        void Disarm();
    }

    public interface ISafetyPolicy
    {
        bool CanRegulate(TemperatureSample? sample, TimeSpan now);
        void Stop();
    }

    public interface ITemperatureRegulator
    {
        ThermalDemand Calculate(TemperatureSample sample, double targetCelsius, TimeSpan now);
        void Reset();
    }
}
