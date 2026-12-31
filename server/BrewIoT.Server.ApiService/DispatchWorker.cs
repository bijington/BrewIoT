using BrewIoT.Device.Contracts.V1;
using BrewIoT.Server.Data.Runs;

namespace BrewIoT.Server.ApiService;

internal sealed class DispatchWorker(DispatchStore store, TimeProvider clock, ILogger<DispatchWorker> logger)
    : BackgroundService
{
    readonly System.Threading.Channels.Channel<(Guid Session, Telemetry Reading)> readings =
        System.Threading.Channels.Channel.CreateBounded<(Guid, Telemetry)>(256);

    public void Enqueue(Guid session, Telemetry reading)
    {
        if (!readings.Writer.TryWrite((session, reading))) logger.LogDebug("Telemetry queue full");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await store.SweepAsync(stoppingToken);
                for (var count = 0; count < 32 && readings.Reader.TryRead(out var item); count++)
                    await store.ReceiveAsync(item.Session, item.Reading, false,
                        (_, _, _) => throw new InvalidOperationException("Telemetry cannot dispatch."), stoppingToken);
            }
            catch (Exception error) when (error is System.Data.Common.DbException or Microsoft.EntityFrameworkCore.DbUpdateException)
            {
                logger.LogWarning("Dispatch maintenance failed ({ErrorType})", error.GetType().Name);
            }
        }
    }
}
