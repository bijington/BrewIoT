using BrewIoT.Shared.Models.V1;
using Microsoft.AspNetCore.Mvc;

namespace BrewIoT.Server.Web.Pages.Devices;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class IndexModel(OperatorSessions sessions) : Microsoft.AspNetCore.Mvc.RazorPages.PageModel
{
    OperatorClient Api => sessions.Find(User)!.Client;
    public DeviceDto[] Items { get; private set; } = [];
    public int Offset { get; private set; }

    public Task<IActionResult> OnGetAsync(int offset, CancellationToken ct)
    {
        Offset = Math.Max(0, offset);
        return CallAsync(async () => Items = await Api.DevicesAsync(Offset, ct: ct), redirect: false);
    }

    public Task<IActionResult> OnPostRegisterAsync(DeviceCreate input, CancellationToken ct) =>
        CallAsync(() => Api.RegisterAsync(input, ct));

    public Task<IActionResult> OnPostRenameAsync(Guid id, DeviceEdit input, CancellationToken ct) =>
        CallAsync(() => Api.RenameAsync(id, input, ct));

    public Task<IActionResult> OnPostArchiveAsync(Guid id, long version, CancellationToken ct) =>
        CallAsync(() => Api.ArchiveDeviceAsync(id, version, ct));

    async Task<IActionResult> CallAsync(Func<Task> action, bool redirect = true)
    {
        if (!ModelState.IsValid) return Page();
        try
        {
            await action();
            if (redirect) return RedirectToPage();
        }
        catch (HttpRequestException error)
        {
            ModelState.AddModelError("", $"API request failed ({error.StatusCode?.ToString() ?? "unavailable"}). Check credentials and input or reload.");
        }
        catch (OperationCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            ModelState.AddModelError("", "API timed out. Reload to check the result.");
        }
        return Page();
    }
}
