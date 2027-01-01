using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BrewIoT.Shared.Models.V1;

public sealed record ChartPoint(DateTimeOffset Time, decimal? Liquid, decimal? Target);
public sealed record ChartMark(float X, float Y, bool Target, bool Connect);
public sealed record TemperatureChart(decimal Low, decimal High, ChartMark[] Marks)
{
    public static TemperatureChart Create(ChartPoint[] points, DateTimeOffset start, DateTimeOffset end, TimeSpan gap)
    {
        var values = points.SelectMany(p => new[] { p.Liquid, p.Target }).OfType<decimal>().DefaultIfEmpty().ToArray();
        var low = decimal.Floor(values.Min()) - 1;
        var high = decimal.Ceiling(values.Max()) + 1;
        List<ChartMark> marks = [];
        foreach (var target in new[] { true, false })
        {
            DateTimeOffset? previous = null;
            foreach (var point in points)
            {
                var value = target ? point.Target : point.Liquid;
                if (value == null) { previous = null; continue; }
                marks.Add(new((float)((point.Time - start) / (end - start)),
                    (float)((high - value.Value) / (high - low)), target,
                    previous is { } last && point.Time - last <= gap));
                previous = point.Time;
            }
        }
        return new(low, high, marks.ToArray());
    }
}

public sealed record RunHistory(JobDto Job, string Title, string Outcome, DateTimeOffset From, DateTimeOffset To,
    TemperatureChart Chart, string[] Timeline, string Csv, bool MoreSamples, bool MoreEvents, bool MoreDays)
{
    public IEnumerable<float> Boundaries => Job.Stages.Select(s => s.StartedUtc).OfType<DateTimeOffset>()
        .Where(t => t > From && t < To).Select(t => (float)((t - From) / (To - From)));

    public IEnumerable<string> Stages => Job.Stages.Select(stage =>
        $"Stage {stage.Order} · {stage.Status} · " +
        (stage.StartedUtc is { } start ? Stamp(start) : "No start recorded") +
        (stage.CompletedUtc is { } finish ? $" – {Stamp(finish)}" : ""));

    public static Uri? Dashboard(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.AbsolutePath == "/"
            ? uri : null;

    public static string Stamp(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss 'UTC'",
        System.Globalization.CultureInfo.InvariantCulture);

    public static async Task<RunHistory> LoadAsync(OperatorClient api, Guid id, int day, int sampleOffset,
        int eventOffset, bool averages, CancellationToken ct)
    {
        var job = await api.JobAsync(id, ct);
        var end = job.FinishedUtc ?? DateTimeOffset.UtcNow;
        if (day < 0 || day > Math.Max(0, (end - job.CreatedUtc).TotalDays) || sampleOffset < 0 || eventOffset < 0)
            throw new ArgumentException("Invalid history window.");
        var start = job.CreatedUtc.AddDays(day);
        var to = end < start.AddDays(1) ? end.AddTicks(1) : start.AddDays(1);
        if (to <= start) to = start.AddTicks(1);
        var batch = await api.BatchAsync(job.BatchId, ct);
        var device = await api.DeviceAsync(job.DeviceId, ct);
        var events = await api.EventsAsync(id, eventOffset, 25, ct);
        var timeline = events.Select(e =>
        {
            var stage = job.Stages.FirstOrDefault(s => s.Id == e.StageId);
            return $"{Stamp(e.OccurredUtc)} · {e.EventType}" + (stage == null ? "" : $" · stage {stage.Order}") +
                (e.ReasonCode == null ? "" : $" · {e.ReasonCode}");
        }).ToArray();
        var reason = job.TerminalReason ?? (job.ReportedState == null ? job.LatestCommand?.RejectionReason : null);
        var outcome = (job.ReportedState ?? job.RequestedState) + (reason == null ? "" : $" · {reason}");
        ChartPoint[] points;
        var csv = new StringBuilder();
        var more = false;
        var gap = TimeSpan.FromSeconds(30);
        if (averages)
        {
            var buckets = await api.BucketsAsync(job.DeviceId, start, to, 5, id, ct);
            points = buckets.Select(b => new ChartPoint(b.FromUtc, b.MeanC, b.MeanTargetC)).ToArray();
            gap = TimeSpan.FromMinutes(5);
            csv.AppendLine("job_id,from_utc,count,liquid_count,mean_liquid_c,mean_target_c,min_c,max_c,has_fault");
            foreach (var b in buckets)
                csv.AppendLine(FormattableString.Invariant($"{id},{b.FromUtc.UtcDateTime:O},{b.Count},{b.LiquidCount},{b.MeanC},{b.MeanTargetC},{b.MinimumC},{b.MaximumC},{b.HasFault}"));
        }
        else
        {
            var rows = await api.ReadingsAsync(job.DeviceId, start, to, sampleOffset, 100, id, ct);
            more = rows.Length == 100;
            points = rows.Select(r => new ChartPoint(r.SampledUtc, r.LiquidC, r.TargetC)).ToArray();
            csv.AppendLine("job_id,stage_id,sampled_utc,liquid_c,target_c,ambient_c,heating,cooling,fault_flags");
            foreach (var r in rows)
                csv.AppendLine(FormattableString.Invariant($"{id},{r.StageId},{r.SampledUtc.UtcDateTime:O},{r.LiquidC},{r.TargetC},{r.AmbientC},{r.HeatingOutput},{r.CoolingOutput},{r.FaultFlags}"));
            if (points.Length > 0)
            {
                if (sampleOffset > 0) start = points[0].Time;
                if (more) to = points[^1].Time.AddTicks(1);
            }
        }
        return new(job, $"{batch.BatchName} · {device.Name}", outcome, start, to,
            TemperatureChart.Create(points, start, to, gap), timeline, csv.ToString(), more, events.Length == 25,
            job.CreatedUtc.AddDays(day + 1) <= end);
    }
}
