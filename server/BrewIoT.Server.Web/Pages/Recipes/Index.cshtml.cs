using BrewIoT.Shared.Models.V1;
using Microsoft.AspNetCore.Mvc;

namespace BrewIoT.Server.Web.Pages.Recipes;

public class IndexModel(OperatorClient api) : ApiPage
{
    public VersionSummary[] Items { get; private set; } = [];
    public int Offset { get; private set; }

    public Task<IActionResult> OnGetAsync(int offset, CancellationToken ct)
    {
        Offset = Math.Max(0, offset);
        return CallAsync(async () => Items = await api.RecipesAsync(Offset, ct: ct), redirect: false);
    }

    public Task<IActionResult> OnPostCreateAsync(string name, CancellationToken ct) =>
        CallAsync(() => api.CreateAsync(new RecipeContent { Name = name }, ct));
}
