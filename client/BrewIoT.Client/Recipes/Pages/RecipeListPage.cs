using BrewIoT.Shared.Models.V1;
using System.Text.Json;

namespace BrewIoT.Client.Recipes.Pages;

public abstract class RecipeScreen : ContentPage
{
    protected readonly VerticalStackLayout Body = new() { Padding = 20, Spacing = 12, MaximumWidthRequest = 760 };
    protected readonly OperatorClient Api;
    protected readonly ScrollView Scroll;
    CancellationTokenSource? pending;

    protected RecipeScreen(OperatorClient api)
    {
        Api = api;
        Content = Scroll = new ScrollView { Content = Body };
    }

    protected override void OnDisappearing()
    {
        pending?.Cancel();
        base.OnDisappearing();
    }

    protected async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (pending != null) return;
        using var source = new CancellationTokenSource();
        pending = source;
        Body.IsEnabled = false;
        try { await action(source.Token); }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or ArgumentException or OperationCanceledException)
        {
            if (!source.IsCancellationRequested)
                await DisplayAlertAsync("Recipes", RecipeEditor.Error(ex), "OK");
        }
        finally { pending = null; Body.IsEnabled = true; }
    }

    protected Button ActionButton(string label, Func<CancellationToken, Task> action)
    {
        var button = new Button { Text = label };
        button.Clicked += async (_, _) => await RunAsync(action);
        return button;
    }

    protected static Label Heading(string text) => new() { Text = text, FontSize = 20, FontAttributes = FontAttributes.Bold };
}

public sealed class RecipeListPage : RecipeScreen
{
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
