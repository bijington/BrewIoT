using BrewIoT.Shared.Models.V1;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Text.Json;

namespace BrewIoT.Server.Web.Pages.Recipes;

public sealed class IndexModel(OperatorSessions sessions, OperatorClient samples) : PageModel
{
    // Program.cs restricts the sample route to the isolated development server.
    OperatorClient Api => PageContext.ActionDescriptor.ViewEnginePath == "/SampleRecipes"
        ? samples : sessions.Find(User)!.Client;
    public VersionSummary[] Library { get; private set; } = [];
    public VersionDto? Current { get; private set; }
    public BatchDto[] Batches { get; private set; } = [];
    public DeviceDto[] Devices { get; private set; } = [];
    public BatchDto? Selected { get; private set; }
    public TimelinePoint[] Points { get; private set; } = [];
    public string? Total { get; private set; }
    public string? Error { get; private set; }
    [TempData] public string? Notice { get; set; }
    [BindProperty] public RecipeEditor Editor { get; set; } = new();
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty(SupportsGet = true)] public bool Create { get; set; }
    [BindProperty(SupportsGet = true)] public int Offset { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    public bool Editable => Create || Current?.Status == "draft";
    public bool Changed { get; private set; }

    static bool Expected(Exception ex) => ex is ArgumentException or HttpRequestException or JsonException or OperationCanceledException;

    async Task LoadAsync(Guid? batch, CancellationToken ct)
    {
        if (Id == null && !Create)
        {
            Library = await Api.SearchAsync(Search ?? "", Offset, ct);
            return;
        }
        if (Id is Guid id)
        {
            Current = await Api.VersionAsync(id, ct);
            if (Current.Status == "published")
            {
                Batches = await Api.LinkedBatchesAsync(id, Offset, ct);
                if (batch is Guid selected)
                {
                    var item = await Api.BatchAsync(selected, ct);
                    if (item.RecipeVersionId != id) throw new ArgumentException("Select a batch for this revision.");
                    Selected = item;
                }
            }
        }
        Devices = await Api.DevicesAsync(limit: 100, ct: ct);
    }

    void Preview()
    {
        var profile = Editor.Profile();
        Points = RecipeEditor.Timeline(profile);
        Total = StageInput.Duration(profile.Steps.Sum(s => s.DurationSeconds));
    }

    public async Task<IActionResult> OnGetAsync(Guid? batch, CancellationToken ct)
    {
        if (!ModelState.IsValid || Offset < 0 || Id != null && Create) return BadRequest();
        try
        {
            await LoadAsync(batch, ct);
            Editor = RecipeEditor.Open(Current);
            if (Create || Current?.Content.Profile?.Steps.Count > 0) Preview();
        }
        catch (Exception ex) when (Expected(ex)) { Error = RecipeEditor.Error(ex); }
        return Page();
    }

    public async Task<IActionResult> OnPostEditAsync(string command, Guid? device, CancellationToken ct)
    {
        if (!ModelState.IsValid || Id == null && !Create || Id != null && Create) return BadRequest();
        Changed = true;
        try
        {
            await LoadAsync(null, ct);
            if (!Editable && command != "check") return BadRequest();
            if (Current != null && Current.ConcurrencyToken != Editor.Token)
                throw new HttpRequestException(null, null, System.Net.HttpStatusCode.Conflict);
            if (command == "save")
            {
                var saved = await Editor.SaveAsync(Api, Id, ct);
                Notice = "Draft saved.";
                return RedirectToPage(new { id = saved });
            }
            if (command == "check" && !Editable) Editor = RecipeEditor.Open(Current);
            if (command is not ("preview" or "check"))
            {
                var parts = command.Split(':');
                Editor.Change(parts[0], parts.Length == 2 && int.TryParse(parts[1], out var index) ? index : -1);
            }
            ModelState.Clear();
            Preview();
            if (command == "check")
            {
                if (device == null) throw new ArgumentException("Select a controller.");
                await Api.CheckProfileAsync(device.Value, Editor.Profile(), ct);
                Notice = "The reported controller capabilities support these stages. No job was started.";
            }
        }
        catch (Exception ex) when (Expected(ex))
        {
            Error = command == "check" && ex is HttpRequestException
                ? "Cannot confirm compatibility. Check reported limits, modes and controller availability."
                : RecipeEditor.Error(ex);
        }
        return Page();
    }

    public async Task<IActionResult> OnPostManageAsync(string command, Guid token, string? copyName,
        Guid? batch, long? version, string? batchName, string? number, string? notes, CancellationToken ct)
    {
        if (!ModelState.IsValid || Id is not Guid id) return BadRequest();
        try
        {
            switch (command)
            {
                case "publish": await Api.PublishAsync(id, new(token), ct); break;
                case "archive":
                    await Api.ArchiveRecipeAsync(id, new(token), ct);
                    Notice = "Recipe archived.";
                    return RedirectToPage();
                case "draft": case "duplicate":
                    var copy = new CopyRequest(token, copyName?.Trim() ?? "");
                    id = (command == "draft" ? await Api.DraftAsync(id, copy, ct) :
                        await Api.DuplicateAsync(id, copy, ct)).Id;
                    break;
                case "batch":
                    var label = batchName?.Trim() ?? "";
                    if (batch is Guid selected)
                    {
                        if (version == null || (await Api.BatchAsync(selected, ct)).RecipeVersionId != id) return BadRequest();
                        await Api.EditBatchAsync(selected, new(version.Value, label, number, notes), ct);
                    }
                    else batch = (await Api.CreateBatchAsync(new(id, label, number, notes), ct)).Id;
                    break;
                default: return BadRequest();
            }
        }
        catch (Exception ex) when (Expected(ex)) { Notice = RecipeEditor.Error(ex); }
        return RedirectToPage(new { id, batch });
    }
}
