using BrewIoT.Shared.Models.V1;

namespace BrewIoT.Client.Recipes.Pages;

public sealed class RecipeListPage : OperatorPage
{
    protected override string Describe(Exception error) => RecipeEditor.Error(error);

    readonly SearchBar search = new() { Placeholder = "Search all recipe versions", MaxLength = 200 };
    readonly VerticalStackLayout results = new() { Spacing = 10 };
    int offset;

    public RecipeListPage(ClientSession session) : base(session.Connection!.Client)
    {
        Title = "Recipes";
        Body.Add(Heading("Recipe library"));
        Body.Add(search);
        search.SearchButtonPressed += async (_, _) => await RunAsync(ct => Load(0, ct));
        Body.Add(ActionButton("Search", ct => Load(0, ct)));
        Body.Add(ActionButton("New recipe", _ => Navigation.PushAsync(new RecipePage(Api, null))));
        Body.Add(results);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RunAsync(ct => Load(offset, ct));
    }

    async Task Load(int page, CancellationToken ct)
    {
        var versions = await Api.SearchAsync(search.Text ?? "", page, ct);
        offset = page;
        results.Clear();
        foreach (var version in versions)
        {
            var button = ActionButton($"{version.Name} · v{version.RevisionNumber} · {version.Status}", async token =>
            {
                var selected = await Api.VersionAsync(version.Id, token);
                await Navigation.PushAsync(new RecipePage(Api, selected));
            });
            button.LineBreakMode = LineBreakMode.WordWrap;
            results.Add(button);
        }
        if (versions.Length == 0) results.Add(new Label { Text = "No matching recipes." });
        if (page > 0) results.Add(ActionButton("Previous", token => Load(page - 20, token)));
        if (versions.Length == 20) results.Add(ActionButton("Next", token => Load(page + 20, token)));
    }
}
