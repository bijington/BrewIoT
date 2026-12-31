using BrewIoT.Shared.Models.V1;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrewIoT.Server.Web.Pages;

public sealed class IndexModel(OperatorSessions sessions) : PageModel
{
    public DeviceDto[] Devices { get; private set; } = [];
    public string? Error { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        try { Devices = await sessions.Find(User)!.Client.DevicesAsync(limit: 100, ct: ct); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            Error = OperatorConnection.Describe(ex);
        }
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
                await Response.WriteAsync($"data: {status.Message}\n\n", ct);
                await Response.Body.FlushAsync(ct);
                if (status.Snapshot == null && !status.Reconnecting) break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (sessions.Find(User) == null) { }
        return new EmptyResult();
    }
}
