using BrewIoT.Shared.Models.V1;
using static BrewIoT.Shared.Models.V1.RunHistory;

namespace BrewIoT.Client;

public sealed class HistoryPage : OperatorPage
{
    readonly bool canOperate;

    public HistoryPage(OperatorClient api, bool canOperate) : base(api)
    {
        this.canOperate = canOperate;
        Title = "History";
    }

    protected override string Describe(Exception error) => OperatorConnection.Describe(error);

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RunAsync(ct => ListAsync(0, ct));
    }

    async Task ListAsync(int offset, CancellationToken ct)
    {
        var settings = await Api.HistorySettingsAsync(ct);
        var rows = await Api.RunsAsync(offset, ct);
        ct.ThrowIfCancellationRequested();
        Body.Clear();
        Body.Add(Heading("Run history"));
        Body.Add(new Label { Text = $"Readings are retained for {settings.RetentionDays} days." });
        if (canOperate && Dashboard(settings.DashboardUrl) is { } uri)
            Body.Add(ActionButton("Open Aspire diagnostics", async _ =>
            {
                if (!await Browser.Default.OpenAsync(uri, BrowserLaunchMode.External))
                    await DisplayAlertAsync("Diagnostics", "Unable to open the dashboard.", "OK");
            }));
        if (rows.Length == 0) Body.Add(new Label { Text = "No runs on this page." });
        foreach (var row in rows)
        {
            Body.Add(new Label { Text = $"{row.Batch} · {row.Device}" });
            Body.Add(ActionButton($"{Stamp(row.CreatedUtc)} · {row.State}",
                token => ShowAsync(row.Id, offset, 0, 0, 0, false, token)));
        }
        if (offset > 0) Body.Add(ActionButton("Newer runs", token => ListAsync(offset - 25, token)));
        if (rows.Length == 25) Body.Add(ActionButton("Older runs", token => ListAsync(offset + 25, token)));
        await Scroll.ScrollToAsync(0, 0, false);
    }

    async Task ShowAsync(Guid id, int offset, int day, int samples, int events, bool averages, CancellationToken ct)
    {
        var run = await RunHistory.LoadAsync(Api, id, day, samples, events, averages, ct);
        ct.ThrowIfCancellationRequested();
        Body.Clear();
        Body.Add(ActionButton("All runs", token => ListAsync(offset, token)));
        Body.Add(Heading(run.Title));
        Body.Add(new Label { Text = $"{run.Outcome} · {Stamp(run.Job.CreatedUtc)}" });
        Body.Add(Heading($"Day {day + 1} · " + (averages ? "5-minute means" : $"Readings page {samples / 100 + 1}")));
        if (day > 0) Body.Add(ActionButton("Previous day", t => ShowAsync(id, offset, day - 1, 0, events, averages, t)));
        if (run.MoreDays) Body.Add(ActionButton("Next day", t => ShowAsync(id, offset, day + 1, 0, events, averages, t)));
        Body.Add(ActionButton(averages ? "Show readings" : "Show 5-minute means",
            t => ShowAsync(id, offset, day, 0, events, !averages, t)));
        Body.Add(new Label { Text = $"{Stamp(run.From)} – {Stamp(run.To)}" });
        if (run.Chart.Marks.Length == 0) Body.Add(new Label { Text = "No temperatures recorded in this window." });
        else
        {
            Body.Add(new Label { Text = $"Liquid (teal) · Target (orange) · {run.Chart.Low} to {run.Chart.High} °C · Dashed lines mark stage starts" });
            Body.Add(new GraphicsView { HeightRequest = 180, Drawable = new Plot(run) });
        }
        if (samples > 0) Body.Add(ActionButton("Previous readings", t => ShowAsync(id, offset, day, samples - 100, events, false, t)));
        if (run.MoreSamples) Body.Add(ActionButton("Next readings", t => ShowAsync(id, offset, day, samples + 100, events, false, t)));
        Body.Add(ActionButton("Export this view as CSV", async token =>
        {
            try
            {
                var path = Path.Combine(FileSystem.CacheDirectory, $"brew-{id}-{day}-{samples}-{averages}.csv");
                await File.WriteAllTextAsync(path, run.Csv, token);
                await Share.Default.RequestAsync(new ShareFileRequest("Export readings", new ShareFile(path, "text/csv")));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FeatureNotSupportedException)
            {
                await DisplayAlertAsync("History", "Cannot share the CSV on this device.", "OK");
            }
        }));
        Body.Add(Heading("Stages"));
        foreach (var stage in run.Stages) Body.Add(new Label { Text = stage });
        Body.Add(Heading("Events"));
        if (run.Timeline.Length == 0) Body.Add(new Label { Text = "No events on this page." });
        foreach (var entry in run.Timeline) Body.Add(new Label { Text = entry });
        if (events > 0) Body.Add(ActionButton("Earlier events", t => ShowAsync(id, offset, day, samples, events - 25, averages, t)));
        if (run.MoreEvents) Body.Add(ActionButton("Later events", t => ShowAsync(id, offset, day, samples, events + 25, averages, t)));
        await Scroll.ScrollToAsync(0, 0, false);
    }

    sealed class Plot(RunHistory run) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF rect)
        {
            canvas.FillColor = Colors.WhiteSmoke;
            canvas.FillRectangle(rect);
            canvas.StrokeSize = 2;
            float lastX = 0, lastY = 0;
            canvas.StrokeColor = Colors.SlateGray;
            canvas.StrokeDashPattern = [5, 5];
            foreach (var boundary in run.Boundaries)
            {
                var x = 3 + boundary * (rect.Width - 6);
                canvas.DrawLine(x, 0, x, rect.Height);
            }
            canvas.StrokeDashPattern = null;
            foreach (var mark in run.Chart.Marks)
            {
                canvas.StrokeColor = canvas.FillColor = Color.FromArgb(mark.Target ? "#a44707" : "#00766c");
                var x = 3 + mark.X * (rect.Width - 6);
                var y = 3 + mark.Y * (rect.Height - 6);
                if (mark.Connect) canvas.DrawLine(lastX, lastY, x, y);
                canvas.FillCircle(x, y, 2);
                (lastX, lastY) = (x, y);
            }
        }
    }
}
