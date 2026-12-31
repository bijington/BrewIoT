using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Core;

namespace BrewIoT.Device.Simulator;

public sealed class SimulatedLink : IDeviceTransport<IDeviceMessage, IDeviceCommand>
{
    readonly System.Threading.Channels.Channel<IDeviceMessage> reports =
        System.Threading.Channels.Channel.CreateBounded<IDeviceMessage>(64);
    readonly System.Threading.Channels.Channel<IDeviceCommand> commands =
        System.Threading.Channels.Channel.CreateBounded<IDeviceCommand>(8);

    public bool Connected { get; private set; } = true;
    public int Dropped { get; private set; }

    public void Disconnect()
    {
        Connected = false;
        while (reports.Reader.TryRead(out _)) Dropped++;
        while (commands.Reader.TryRead(out _)) { }
    }

    internal void Connect() => Connected = true;

    public bool TryPublish(IDeviceMessage report)
    {
        if (Connected && reports.Writer.TryWrite(report)) return true;
        Dropped++;
        return false;
    }

    public bool TryRead([NotNullWhen(true)] out IDeviceMessage? report) => reports.Reader.TryRead(out report);
    public bool TrySend(IDeviceCommand command) => Connected && commands.Writer.TryWrite(command);
    public bool TryReceive(out IDeviceCommand command) => commands.Reader.TryRead(out command!);
}

public sealed class MemoryStateStore : IDeviceStateStore
{
    byte[]? saved;
    public bool FailWrites { get; set; }

    public Task<byte[]?> LoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(saved?.ToArray());
    }

    public Task ReplaceAsync(ReadOnlyMemory<byte> checkpoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FailWrites) throw new IOException("Simulated checkpoint failure.");
        saved = checkpoint.ToArray();
        return Task.CompletedTask;
    }
}
