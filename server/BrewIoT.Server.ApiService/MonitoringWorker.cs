using BrewIoT.Server.ApiService.V1;
using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Data.Runs;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.ApiService;

internal sealed record MonitoringSettings(TimeSpan Timeout, TimeSpan Retention);

internal sealed class MonitoringWorker(IDbContextFactory<BrewContext> factory, Snapshots snapshots,
    HistoryStore history, MonitoringSettings settings, TimeProvider clock, ILogger<MonitoringWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15), clock);
        var cycle = 0;
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var now = clock.GetUtcNow();
                await using var db = await factory.CreateDbContextAsync(stoppingToken);
                var connection = snapshots.Connection;
                var active = connection == null ? 0 : await (
                    from c in db.Set<DeviceContact>()
                    join d in db.Set<Controller>() on c.DeviceId equals d.Id
                    where d.ArchivedUtc == null && c.ConnectionId == connection && !c.Disconnected &&
                        c.PulseUtc > now - settings.Timeout && c.PulseUtc <= now.AddSeconds(5)
                    select c.DeviceId).CountAsync(stoppingToken);
                DeviceDiagnostics.Active.Record(active);
                if (cycle++ % 4 != 0) continue;
                var devices = await db.Set<Controller>().Select(d => d.Id).ToListAsync(stoppingToken);
                foreach (var device in devices)
                {
                    var count = await history.PruneAsync(device, now - settings.Retention, stoppingToken);
                    if (count > 0) logger.LogInformation("Expired {Count} samples for {DeviceId}", count, device);
                }
            }
            catch (Exception e) when (e is System.Data.Common.DbException or DbUpdateException)
            {
                logger.LogWarning("History maintenance failed ({ErrorType})", e.GetType().Name);
            }
        }
    }
}
