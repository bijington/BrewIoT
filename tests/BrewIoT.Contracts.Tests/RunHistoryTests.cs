using BrewIoT.Shared.Models.V1;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class RunHistoryTests
{
    [Fact]
    public void ChartUsesElapsedTimeAndBreaksEachSeriesIndependently()
    {
        var start = DateTimeOffset.UnixEpoch;
        var chart = TemperatureChart.Create([
            new(start, 20, 19),
            new(start.AddSeconds(10), null, 20),
            new(start.AddSeconds(20), 21, 20),
            new(start.AddSeconds(60), 21, 20)
        ], start, start.AddSeconds(100), TimeSpan.FromSeconds(30));
        Assert.Equal(new[] { false, true, true, false }, chart.Marks.Where(m => m.Target).Select(m => m.Connect));
        Assert.All(chart.Marks.Where(m => !m.Target), m => Assert.False(m.Connect));
        Assert.Equal(0.6f, chart.Marks[^1].X);
        Assert.Empty(TemperatureChart.Create([], start, start.AddDays(1), TimeSpan.FromMinutes(5)).Marks);
    }

    [Theory]
    [InlineData("http://localhost/")]
    [InlineData("https://user:pass@example.com")]
    [InlineData("https://example.com/?token=abc")]
    [InlineData("https://example.com/login/abc")]
    [InlineData("https://example.com/#abc")]
    [InlineData("javascript:alert(1)")]
    public void DashboardRequiresBareHttpsOrigin(string url)
    {
        Assert.Null(RunHistory.Dashboard(url));
        Assert.Equal("https://localhost:18888/", RunHistory.Dashboard("https://localhost:18888")?.AbsoluteUri);
    }

    [SessionFact]
    public async Task HistoryMatchesRazor()
    {
        using var session = new OperatorConnection(Environment.GetEnvironmentVariable("BREWIOT_EDITOR_API")!,
            Environment.GetEnvironmentVariable("BREWIOT_EDITOR_TOKEN")!);
        var id = Guid.Parse(Environment.GetEnvironmentVariable("BREWIOT_HISTORY_JOB")!);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        Assert.Contains(await session.Client.RunsAsync(0, ct), r => r.Id == id);
        var history = await RunHistory.LoadAsync(session.Client, id, 0, 0, 0, false, ct);
        Assert.Equal(Environment.GetEnvironmentVariable("BREWIOT_HISTORY_CSV"), history.Csv);
        Assert.All(history.Csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1),
            line => Assert.StartsWith(id.ToString(), line));
        var means = await RunHistory.LoadAsync(session.Client, id, 0, 0, 0, true, ct);
        Assert.StartsWith("job_id,from_utc", means.Csv);
    }
}
