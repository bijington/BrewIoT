using BrewIoT.Server.Data.Contexts;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.Data.Runs;

public sealed record ReadingSummary(DateTimeOffset Start, int Count, int LiquidCount,
    decimal? Minimum, decimal? Mean, decimal? Maximum, decimal? Target, bool HasFault);

public sealed class HistoryStore(IDbContextFactory<BrewContext> factory)
{
    public async Task<List<ReadingSummary>> SummarizeAsync(Guid device, DateTimeOffset from,
        DateTimeOffset to, int minutes, CancellationToken ct, Guid? jobId = null)
    {
        if (minutes is not (1 or 5 or 15 or 60 or 360 or 1440) || to <= from ||
            to - from > TimeSpan.FromDays(90) || to - from > TimeSpan.FromMinutes(minutes * 1000))
            throw new ArgumentException("Use a supported resolution and at most 1,000 buckets over 90 days.");

        // Read only the indexed range. Never materialize the raw history or fill gaps with zeroes.
        const int maxSamples = 1_000_000;
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.Set<ControllerReading>().Where(r => r.DeviceId == device && (jobId == null || r.JobId == jobId) && r.SampledUtc >= from && r.SampledUtc < to)
            .OrderBy(r => r.SampledUtc).Select(r => new { r.SampledUtc, r.LiquidC, r.TargetC, r.FaultFlags })
            .Take(maxSamples + 1);
        var buckets = new List<ReadingSummary>();
        var width = TimeSpan.FromMinutes(minutes).Ticks;
        Bucket? current = null;
        var samples = 0;
        await foreach (var row in query.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (++samples > maxSamples) throw new ArgumentException("Too many samples. Request a shorter range.");
            var start = from.AddTicks((row.SampledUtc - from).Ticks / width * width);
            if (current?.Start != start)
            {
                if (current != null) buckets.Add(current.Summary());
                current = new Bucket(start);
            }
            current.Add(row.LiquidC, row.TargetC, row.FaultFlags);
        }
        if (current != null) buckets.Add(current.Summary());
        return buckets;
    }

    sealed class Bucket(DateTimeOffset start)
    {
        public DateTimeOffset Start { get; } = start;
        int count, liquids, targets;
        decimal sum, targetSum;
        decimal? min, max;
        bool fault;

        public void Add(decimal? liquid, decimal? target, long flags)
        {
            count++;
            fault |= flags != 0;
            if (liquid is decimal value)
            {
                liquids++;
                sum += value;
                min = Math.Min(value, min ?? value);
                max = Math.Max(value, max ?? value);
            }
            if (target is decimal setpoint)
            {
                targets++;
                targetSum += setpoint;
            }
        }

        public ReadingSummary Summary() => new(Start, count, liquids, min,
            liquids == 0 ? null : decimal.Round(sum / liquids, 3), max,
            targets == 0 ? null : decimal.Round(targetSum / targets, 3), fault);
    }

    public async Task<int> PruneAsync(Guid device, DateTimeOffset cutoff, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var expired = db.Set<ControllerReading>().Where(r => r.DeviceId == device && r.SampledUtc < cutoff)
            .OrderBy(r => r.SampledUtc).Take(512).Select(r => r.Id);
        return await db.Set<ControllerReading>().Where(r => expired.Contains(r.Id)).ExecuteDeleteAsync(ct);
    }
}
