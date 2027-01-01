using BrewIoT.Shared.Models.V1;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrewIoT.Server.Web.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HistoryModel(OperatorSessions sessions) : PageModel
{
    public RunSummary[] Runs { get; private set; } = [];
    public RunHistory? Run { get; private set; }
    public HistorySettings? Settings { get; private set; }
    public string? Error { get; private set; }
    [BindProperty(SupportsGet = true)] public int Offset { get; set; }
    [BindProperty(SupportsGet = true)] public int Day { get; set; }
    [BindProperty(SupportsGet = true)] public int Samples { get; set; }
    [BindProperty(SupportsGet = true)] public int Events { get; set; }
    [BindProperty(SupportsGet = true)] public bool Averages { get; set; }

    public string Link(int? day = null, int? samples = null, int? events = null,
        bool? averages = null, bool csv = false) =>
        Url.Page("/History", new { jobId = Run!.Job.Id, Offset, Day = day ?? Day, Samples = samples ?? Samples,
            Events = events ?? Events, Averages = averages ?? Averages, csv })!;

    public async Task<IActionResult> OnGetAsync(Guid? jobId, bool csv, CancellationToken ct)
    {
        if (!ModelState.IsValid || Offset < 0 || (csv && jobId == null)) return BadRequest();
        var api = sessions.Find(User)!.Client;
        try
        {
            if (jobId is Guid id)
            {
                Run = await RunHistory.LoadAsync(api, id, Day, Samples, Events, Averages, ct);
                if (csv) return File(System.Text.Encoding.UTF8.GetBytes(Run.Csv), "text/csv", $"brew-{id}.csv");
            }
            else
            {
                Settings = await api.HistorySettingsAsync(ct);
                Runs = await api.RunsAsync(Offset, ct);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (csv) return BadRequest();
            Error = ex is ArgumentException ? ex.Message : OperatorConnection.Describe(ex);
        }
        return Page();
    }
}
