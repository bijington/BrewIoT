using BrewIoT.Shared.Models.V1;

namespace BrewIoT.Client;

public sealed class ConnectionPage : ContentPage
{
    readonly ClientSession session;
    readonly Entry address = new() { Placeholder = "https://brew.local", Keyboard = Keyboard.Url };
    readonly Entry token = new() { Placeholder = "Access token", IsPassword = true, MaxLength = 1024 };
    readonly Label message = new();
    readonly Button connect = new() { Text = "Sign in and save" };
    readonly Button forget = new() { Text = "Forget saved connection" };
    bool restore;

    public ConnectionPage(ClientSession session, bool restore)
    {
        this.session = session;
        this.restore = restore;
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 28, Spacing = 16, MaximumWidthRequest = 520,
                Children =
                {
                    new Label { Text = "BrewIoT", FontSize = 32, FontAttributes = FontAttributes.Bold },
                    new Label { Text = "Connect to your brewing server over HTTPS." },
                    address, token, connect, forget, message
                }
            }
        };
        address.TextChanged += (_, _) => token.Text = "";
        connect.Clicked += async (_, _) => await SignInAsync(false);
        forget.Clicked += (_, _) =>
        {
            try { session.Forget(); message.Text = "Saved connection removed."; }
            catch (Exception) { message.Text = "Secure storage unavailable. Check device settings."; }
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!restore) return;
        restore = false;
        await SignInAsync(true);
    }

    async Task SignInAsync(bool saved)
    {
        connect.IsEnabled = forget.IsEnabled = address.IsEnabled = token.IsEnabled = false;
        message.Text = "Checking connection…";
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            if (saved)
            {
                if (!await session.RestoreAsync(deadline.Token)) { message.Text = ""; return; }
            }
            else await session.ConnectAsync(address.Text?.Trim() ?? "", token.Text ?? "", true, deadline.Token);
            if (Window != null) Window.Page = new AppShell(session);
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
        {
            message.Text = OperatorConnection.Describe(ex);
        }
        catch (Exception) { message.Text = "Could not open the saved connection. Check secure storage."; }
        finally
        {
            token.Text = "";
            connect.IsEnabled = forget.IsEnabled = address.IsEnabled = token.IsEnabled = true;
        }
    }
}

public sealed class StatusPage : ContentPage
{
    readonly ClientSession session;
    readonly Label status = new() { FontSize = 22 };
    readonly Picker picker = new() { Title = "Select a controller" };
    DeviceDto[] devices = [];
    CancellationTokenSource? active;

    public StatusPage(ClientSession session)
    {
        this.session = session;
        var logout = new Button { Text = "Sign out and forget" };
        var refresh = new Button { Text = "Refresh controllers" };
        Content = new VerticalStackLayout
        {
            Padding = 24, Spacing = 18, Children =
            {
                new Label { Text = "Controller status", FontSize = 28, FontAttributes = FontAttributes.Bold },
                new Label { Text = session.CanOperate ? "Operator" : "Reader" },
                picker, status, refresh, logout
            }
        };
        refresh.Clicked += async (_, _) => await WatchAsync(true);
        picker.SelectedIndexChanged += async (_, _) =>
        {
            if (picker.SelectedIndex >= 0) await WatchAsync(false);
        };
        logout.Clicked += (_, _) =>
        {
            active?.Cancel();
            try { session.Forget(); }
            catch (Exception) { status.Text = "Could not clear secure storage. Retry sign out."; return; }
            if (Window != null) Window.Page = new ConnectionPage(session, false);
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await WatchAsync(true);
    }

    protected override void OnDisappearing()
    {
        active?.Cancel();
        base.OnDisappearing();
    }

    async Task WatchAsync(bool refresh)
    {
        active?.Cancel();
        using var current = new CancellationTokenSource();
        active = current;
        var ct = current.Token;
        if (session.Connection is not { } connection) { active = null; return; }
        status.Text = "Connecting…";
        try
        {
            if (refresh)
            {
                var list = await connection.Client.DevicesAsync(limit: 100, ct: ct);
                ct.ThrowIfCancellationRequested();
                devices = list;
                picker.SelectedIndex = -1;
                picker.ItemsSource = list.Select(d => d.Name).ToList();
                if (list.Length == 0) status.Text = "No registered controllers.";
                else picker.SelectedIndex = 0;
                return;
            }
            var id = devices[picker.SelectedIndex].Id;
            await foreach (var update in connection.WatchAsync(id, ct))
                if (!ct.IsCancellationRequested) status.Text = update.Message;
        }
        catch (Exception ex) when (ct.IsCancellationRequested || ex is HttpRequestException or
            OperationCanceledException or System.Text.Json.JsonException)
        {
            if (!ct.IsCancellationRequested) status.Text = OperatorConnection.Describe(ex);
        }
        finally { if (active == current) active = null; }
    }
}
