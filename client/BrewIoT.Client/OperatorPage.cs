using BrewIoT.Shared.Models.V1;

namespace BrewIoT.Client;

public sealed class OperatorPage : ContentPage
{
    readonly Entry address = new() { Text = "https://localhost:7207", Placeholder = "HTTPS API address" };
    readonly Entry token = new() { IsPassword = true, Placeholder = "API token", MaxLength = 2048 };
    readonly Entry name = new() { Placeholder = "Recipe name" };
    readonly Label status = new();
    readonly VerticalStackLayout rows = new() { Spacing = 12 };
    readonly Button previous = new() { Text = "Previous" };
    readonly Button next = new() { Text = "Next" };
    readonly Button create = new() { Text = "Create draft" };
    readonly VerticalStackLayout layout = new() { Padding = 20, Spacing = 12 };
    HttpClient? http;
    OperatorClient? api;
    bool recipes;
    int offset;

    public OperatorPage()
    {
        var connect = new Button { Text = "Connect" };
        connect.Clicked += async (_, _) =>
        {
            if (!Uri.TryCreate(address.Text, UriKind.Absolute, out var url) ||
                url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length != 0 ||
                token.Text is not { Length: >= 32 } secret || secret.Any(ch => ch is < '!' or > '~'))
            {
                status.Text = "Enter an HTTPS address and API token.";
                return;
            }
            http = new HttpClient { BaseAddress = new Uri(url, "/"), Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.Authorization = new("Bearer", secret);
            api = new OperatorClient(http);
            token.Text = "";
            ShowLibrary();
            await LoadAsync(false, 0);
        };
        previous.Clicked += async (_, _) => await LoadAsync(recipes, offset - 25);
        next.Clicked += async (_, _) => await LoadAsync(recipes, offset + 25);
        create.Clicked += async (_, _) => await LoadAsync(true, 0, true);
        login = new VerticalStackLayout { Spacing = 12, Children = { address, token, connect } };
        layout.Add(login);
        layout.Add(status);
        Content = new ScrollView { Content = layout };
    }

    readonly VerticalStackLayout login;

    void ShowLibrary()
    {
        var devices = new Button { Text = "Devices" };
        var versions = new Button { Text = "Recipes" };
        var disconnect = new Button { Text = "Disconnect" };
        devices.Clicked += async (_, _) => await LoadAsync(false, 0);
        versions.Clicked += async (_, _) => await LoadAsync(true, 0);
        disconnect.Clicked += (_, _) =>
        {
            http?.Dispose();
            http = null;
            api = null;
            name.Text = status.Text = "";
            rows.Clear();
            layout.Clear();
            layout.Add(login);
            layout.Add(status);
        };
        layout.Clear();
        layout.Add(new HorizontalStackLayout { Spacing = 8, Children = { devices, versions } });
        layout.Add(status);
        layout.Add(name);
        layout.Add(create);
        layout.Add(rows);
        layout.Add(new HorizontalStackLayout { Spacing = 8, Children = { previous, next } });
        layout.Add(disconnect);
    }

    async Task LoadAsync(bool showRecipes, int start, bool save = false)
    {
        if (api == null || !layout.IsEnabled) return;
        layout.IsEnabled = false;
        rows.Clear();
        recipes = showRecipes;
        offset = start;
        create.IsVisible = name.IsVisible = recipes;
        previous.IsEnabled = offset > 0;
        next.IsEnabled = false;
        status.Text = "Loading…";
        try
        {
            if (save)
            {
                await api.CreateAsync(new RecipeContent { Name = name.Text?.Trim() ?? "" });
                name.Text = "";
            }
            if (recipes)
            {
                foreach (var recipe in await api.RecipesAsync(offset))
                    rows.Add(new Label { Text = $"{recipe.Name} · v{recipe.RevisionNumber} · {recipe.Status}" });
            }
            else
            {
                foreach (var device in await api.DevicesAsync(offset))
                    rows.Add(new Label { Text = $"{device.Name} · {device.Platform} · {device.FirmwareVersion}" });
            }
            next.IsEnabled = rows.Count == 25;
            status.Text = rows.Count == 0 ? "No entries" : recipes ? "Recipes" : "Devices";
        }
        catch (HttpRequestException error)
        {
            status.Text = $"API request failed ({error.StatusCode?.ToString() ?? "unavailable"}). Check the address, token and input.";
        }
        catch (OperationCanceledException) { status.Text = "Request timed out."; }
        catch (System.Text.Json.JsonException) { status.Text = "Unexpected API response."; }
        finally { layout.IsEnabled = true; }
    }
}
