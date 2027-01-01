using BrewIoT.Shared.Models.V1;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Globalization;
using System.Net;

namespace BrewIoT.Server.Web.Pages;

public sealed class WorkspaceModel(OperatorClient client) : PageModel
{
    public VersionSummary[] Library { get; private set; } = [];
    public VersionDto Selected { get; private set; } = null!;
    [TempData] public string? Message { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid? id, CancellationToken ct)
    {
        Library = await client.RecipesAsync(limit: 100, ct: ct);
        if (Library.Length == 0) return NotFound();
        Selected = await client.VersionAsync(Library.FirstOrDefault(v => v.Id == id)?.Id ?? Library[0].Id, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string action, Guid id, Guid token, string? name,
        decimal[] temperatures, long[] seconds, CancellationToken ct)
    {
        try
        {
            if (!ModelState.IsValid) throw new ArgumentException();
            if (action == "create")
            {
                if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException();
                var draft = await client.CreateAsync(new RecipeContent
                {
                    Name = name.Trim(),
                    Profile = new FermentationProfileDto
                    {
                        Name = "Single stage",
                        Steps = [new FermentationStepDto
                        {
                            Order = 1, Name = "Primary", Phase = "fermentation", TargetC = 18,
                            ToleranceC = 0.5m, DurationSeconds = 604800, ControlMode = "auto",
                            TimingMode = "fromTarget", StabilisationSeconds = 60
                        }]
                    }
                }, ct);
                id = draft.Id;
                Message = "Draft created. Review the starter profile before publishing.";
            }
            else
            {
                var current = await client.VersionAsync(id, ct);
                if (current.ConcurrencyToken != token)
                    throw new HttpRequestException(null, null, HttpStatusCode.Conflict);
                switch (action)
                {
                    case "draft":
                        id = (await client.DraftAsync(id, new(token, current.Content.Name), ct)).Id;
                        Message = "New draft created. The published version is unchanged.";
                        break;
                    case "publish":
                        await client.PublishAsync(id, new(token), ct);
                        Message = "Version published. No device was started.";
                        break;
                    case "save":
                        var profile = current.Content.Profile ?? throw new ArgumentException();
                        if (temperatures.Length != profile.Steps.Count || seconds.Length != profile.Steps.Count ||
                            seconds.Length == 0 || seconds.Any(value => value < 1 || value > long.MaxValue / seconds.Length)) throw new ArgumentException();
                        var steps = profile.Steps.Select((step, i) => step with
                        {
                            TargetC = temperatures[i], DurationSeconds = seconds[i]
                        }).ToList();
                        await client.EditProfileAsync(id, new(token, profile with { Steps = steps }), ct);
                        Message = "Draft profile saved.";
                        break;
                    default: return BadRequest();
                }
            }
        }
        catch (ArgumentException) { Message = "Check the name, temperatures and whole seconds, then try again."; }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity)
        {
            Message = ex.StatusCode == HttpStatusCode.Conflict ? "Recipe changed. Review the latest version before saving."
                : "The API rejected this change. Check the values and try again.";
        }
        return RedirectToPage(new { id });
    }

    public static string Num(decimal number) => number.ToString("0.###", CultureInfo.InvariantCulture);
    public static string Duration(long seconds) => seconds % 86400 == 0 ? $"{seconds / 86400} d" : $"{Num(seconds / 3600m)} h";
}
