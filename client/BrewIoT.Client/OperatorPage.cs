using BrewIoT.Shared.Models.V1;
using System.Text.Json;

namespace BrewIoT.Client;

public abstract class OperatorPage : ContentPage
{
    protected readonly VerticalStackLayout Body = new() { Padding = 20, Spacing = 12, MaximumWidthRequest = 760 };
    protected readonly OperatorClient Api;
    protected readonly ScrollView Scroll;
    CancellationTokenSource? pending;

    protected OperatorPage(OperatorClient api)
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
                await DisplayAlertAsync(Title ?? "BrewIoT", Describe(ex), "OK");
        }
        finally { pending = null; Body.IsEnabled = true; }
    }

    protected abstract string Describe(Exception error);

    protected Button ActionButton(string label, Func<CancellationToken, Task> action)
    {
        var button = new Button { Text = label };
        button.Clicked += async (_, _) => await RunAsync(action);
        return button;
    }

    protected static Label Heading(string text) => new() { Text = text, FontSize = 20, FontAttributes = FontAttributes.Bold };
}
