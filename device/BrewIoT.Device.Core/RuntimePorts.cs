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
