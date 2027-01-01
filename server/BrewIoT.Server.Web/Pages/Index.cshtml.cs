using BrewIoT.Shared.Models.V1;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrewIoT.Server.Web.Pages;

public sealed class IndexModel(OperatorSessions sessions) : PageModel
{
    public DeviceDto[] Devices { get; private set; } = [];
    public string? Error { get; private set; }

    public BatchDto[] Batches { get; private set; } = [];
    public StartReview? Review { get; private set; }
    public Guid? Device { get; private set; }
    public Guid? Batch { get; private set; }
    [TempData] public string? Notice { get; set; }

    public async Task OnGetAsync(Guid? device, Guid? batch, CancellationToken ct)
    {
        Device = device;
        Batch = batch;
        var api = sessions.Find(User)!.Client;
        try
        {
            Devices = await api.DevicesAsync(limit: 100, ct: ct);
            if (User.IsInRole("Operator"))
            {
                Batches = (await api.BatchesAsync(limit: 100, ct: ct)).Where(b => b.Status != "completed").ToArray();
                if (batch.HasValue && Batches.All(b => b.Id != batch))
                    Batches = [await api.BatchAsync(batch.Value, ct), .. Batches];
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            Error = OperatorConnection.Describe(ex);
        }
    }

    public async Task<IActionResult> OnPostAsync(Guid device, Guid? batch, int? policy, Guid? job,
        string command, CancellationToken ct)
    {
        if (!User.IsInRole("Operator")) return Forbid();
        if (!ModelState.IsValid || device == Guid.Empty) return BadRequest();
        var api = sessions.Find(User)!.Client;
        try
        {
            if (command == "check" && batch.HasValue)
            {
                Review = await StartReview.CheckAsync(api, device, batch.Value, ct);
                return Page();
            }
            if (command == "start" && batch.HasValue && policy is > 0)
                await api.StartAsync(new(device, batch.Value), policy.Value, ct);
            else if (job.HasValue && command is "pause" or "resume" or "cancel")
            {
                if ((await api.SnapshotAsync(device, ct)).ActiveJobId != job.Value)
                    throw new ArgumentException("This job is no longer active on the selected controller.");
                await JobDashboard.ControlAsync(api, job.Value, command, ct);
            }
            else return BadRequest();
            Notice = "Request submitted. Check the controller report for execution.";
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            Notice = JobDashboard.Error(ex);
        }
        return RedirectToPage(new { device, batch });
    }

    public async Task<IActionResult> OnGetWatchAsync(Guid id, CancellationToken ct)
    {
        if (id == Guid.Empty || sessions.Find(User) is not { } session) return BadRequest();
        Response.ContentType = "text/event-stream";
        try
        {
            await foreach (var status in session.WatchAsync(id, ct))
            {
                if (sessions.Find(User) != session) break;
                var data = System.Text.Json.JsonSerializer.Serialize(JobDashboard.From(status));
                await Response.WriteAsync($"data: {data}\n\n", ct);
                await Response.Body.FlushAsync(ct);
                if (status.Snapshot == null && !status.Reconnecting) break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (sessions.Find(User) == null) { }
        return new EmptyResult();
    }
}
