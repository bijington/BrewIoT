using BrewIoT.Shared.Models.V1;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrewIoT.Server.Web.Pages.Devices;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SettingsModel(OperatorSessions sessions) : PageModel
{
    OperatorClient Api => sessions.Find(User)!.Client;
    public DeviceSettings? Settings { get; private set; }
    [TempData] public string? Notice { get; set; }

    public async Task OnGetAsync(Guid id, CancellationToken ct)
    {
        try { Settings = await DeviceSettings.LoadAsync(Api, id, ct); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            ModelState.AddModelError("", DeviceSettings.Error(ex));
        }
    }

    public async Task<IActionResult> OnPostAsync(Guid id, Guid token, string mode, string timeout,
        string? maximum, bool unlimited, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            try
            {
                var edit = DeviceSettings.Edit(token, mode, timeout, maximum, unlimited);
                var result = await Api.RequestPolicyAsync(id, edit, ct);
                Notice = $"Requested revision {result.RevisionNumber}. Refresh to check acknowledgement.";
                return RedirectToPage(new { id });
            }
            catch (Exception ex) when (ex is ArgumentException or HttpRequestException or
                OperationCanceledException or System.Text.Json.JsonException)
            {
                ModelState.AddModelError("", DeviceSettings.Error(ex));
            }
        }
        await OnGetAsync(id, ct);
        return Page();
    }
}
