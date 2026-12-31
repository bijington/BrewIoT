using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrewIoT.Server.Web.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public abstract class ApiPage : PageModel
{
    public bool Connected => HttpContext.Session.GetString("token") != null;

    public IActionResult OnPostConnect(string? token)
    {
        HttpContext.Session.Clear();
        if (Request.IsHttps && token is { Length: >= 32 and <= 2048 } && token.All(ch => ch is >= '!' and <= '~'))
            HttpContext.Session.SetString("token", token);
        return RedirectToPage();
    }

    protected async Task<IActionResult> CallAsync(Func<Task> action, bool redirect = true)
    {
        if (!Connected || !ModelState.IsValid) return Page();
        try
        {
            await action();
            if (redirect) return RedirectToPage();
        }
        catch (HttpRequestException error)
        {
            if (error.StatusCode == System.Net.HttpStatusCode.Unauthorized) HttpContext.Session.Clear();
            ModelState.AddModelError("", $"API request failed ({error.StatusCode?.ToString() ?? "unavailable"}). Check credentials and input or reload.");
        }
        catch (OperationCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            ModelState.AddModelError("", "API timed out. Reload to check the result.");
        }
        return Page();
    }
}
