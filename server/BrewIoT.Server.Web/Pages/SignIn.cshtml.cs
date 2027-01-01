using BrewIoT.Shared.Models.V1;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrewIoT.Server.Web.Pages;

public sealed class SignInModel(IConfiguration config, OperatorSessions sessions) : PageModel
{
    public string? Error { get; private set; }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var address = config["Operator:Api"] ?? config["services:apiservice:https:0"];
        if (address == null)
        {
            Error = "Configure the HTTPS API address on the web server.";
            return Page();
        }
        OperatorConnection? connection = null;
        try
        {
            connection = new(address, Request.Form["token"].ToString());
            var role = await connection.Client.SessionAsync(ct);
            sessions.Remove(User);
            var principal = sessions.Create(connection, role.CanOperate);
            connection = null;
            await HttpContext.SignInAsync("Cookies", principal);
            return RedirectToPage("/Index");
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            Error = OperatorConnection.Describe(ex);
            return Page();
        }
        finally { connection?.Dispose(); }
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        sessions.Remove(User);
        await HttpContext.SignOutAsync("Cookies");
        return RedirectToPage();
    }
}
