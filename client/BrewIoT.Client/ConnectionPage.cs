using BrewIoT.Shared.Models.V1;

namespace BrewIoT.Client;

public sealed class ConnectionPage : ContentPage
{
    enum SignInMode { Restore, Save, SessionOnly }

    readonly ClientSession session;
    readonly Entry address = new() { Placeholder = "https://brew.local", Keyboard = Keyboard.Url };
    readonly Entry token = new() { Placeholder = "Access token", IsPassword = true, MaxLength = 1024 };
    readonly Label message = new();
    readonly Button connect = new() { Text = "Sign in and save" };
    readonly Button once = new() { Text = "Sign in for this session only" };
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
                    address, token, connect, once, forget, message
                }
            }
        };
        address.TextChanged += (_, _) => token.Text = "";
        connect.Clicked += async (_, _) => await SignInAsync(SignInMode.Save);
        once.Clicked += async (_, _) => await SignInAsync(SignInMode.SessionOnly);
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
        await SignInAsync(SignInMode.Restore);
    }

    async Task SignInAsync(SignInMode mode)
    {
        connect.IsEnabled = once.IsEnabled = forget.IsEnabled = address.IsEnabled = token.IsEnabled = false;
        message.Text = "Checking connection…";
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            if (mode == SignInMode.Restore)
            {
                if (!await session.RestoreAsync(deadline.Token)) { message.Text = ""; return; }
            }
            else await session.ConnectAsync(address.Text?.Trim() ?? "", token.Text ?? "",
                mode == SignInMode.Save, deadline.Token);
            if (Window != null) Window.Page = new AppShell(session);
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
        {
            message.Text = OperatorConnection.Describe(ex);
        }
        catch (ConnectionStorageException)
        {
            message.Text = "Secure storage unavailable. You can sign in for this session only.";
        }
        finally
        {
            token.Text = "";
            connect.IsEnabled = once.IsEnabled = forget.IsEnabled = address.IsEnabled = token.IsEnabled = true;
        }
    }
}

public sealed class StatusPage : ContentPage
{
    readonly ClientSession session;
    readonly Label status = new() { FontSize = 22 };
    readonly Picker picker = new() { Title = "Select a controller" };
    DeviceDto[] devices = [];
    readonly Label detail = new();
    readonly Label notice = new();
    readonly Picker batches = new() { Title = "Open batch" };
    readonly Button pause = new() { Text = "Pause", IsEnabled = false };
    readonly Button resume = new() { Text = "Resume", IsEnabled = false };
    readonly Button cancel = new() { Text = "Cancel job", IsEnabled = false };
    readonly Button check = new() { Text = "Check before start" };
    BatchDto[] choices = [];
    Guid? jobId;
    bool sending;
    CancellationTokenSource? active;

    public StatusPage(ClientSession session)
    {
        this.session = session;
        var logout = new Button { Text = session.Remembered ? "Sign out and forget" : "Sign out" };
        var refresh = new Button { Text = "Refresh controllers" };
        var panel = new VerticalStackLayout
        {
            Padding = 20, Spacing = 12, Children =
            {
                new Label { Text = "Controller status", FontSize = 28, FontAttributes = FontAttributes.Bold },
                new Label { Text = session.CanOperate ? "Operator" : "Reader" },
                picker, status, detail, notice
            }
        };
        if (session.CanOperate)
        {
            panel.Add(new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, Children = { pause, resume, cancel } });
            panel.Add(batches);
            panel.Add(check);
            pause.Clicked += async (_, _) => await SendAsync("pause");
            resume.Clicked += async (_, _) => await SendAsync("resume");
            cancel.Clicked += async (_, _) => await SendAsync("cancel");
            check.Clicked += async (_, _) => await SendAsync("check");
        }
        panel.Add(refresh);
        panel.Add(logout);
        Content = new ScrollView { Content = panel };
        refresh.Clicked += async (_, _) => await WatchAsync(true);
        picker.SelectedIndexChanged += async (_, _) =>
        {
            if (picker.SelectedIndex >= 0) await WatchAsync(false);
        };
        logout.Clicked += (_, _) =>
        {
            active?.Cancel();
            try
            {
                if (session.Remembered) session.Forget();
                else session.Dispose();
            }
            catch (Exception) { status.Text = "Could not clear secure storage. Retry sign out."; return; }
            if (Window != null) Window.Page = new ConnectionPage(session, false);
        };
    }

    void Show(JobDashboard view)
    {
        status.Text = view.State;
        detail.Text = string.Join("\n", new[] { view.Batch, view.Stage, view.Temperatures, view.Outputs, view.Command }
            .Where(s => s.Length > 0));
        jobId = view.JobId;
        pause.IsEnabled = view.Pause;
        resume.IsEnabled = view.Resume;
        cancel.IsEnabled = view.Cancel;
    }

    async Task SendAsync(string action)
    {
        if (sending || !session.CanOperate || session.Connection is not { } connection ||
            active is not { } subscription || picker.SelectedIndex < 0) return;
        var device = devices[picker.SelectedIndex].Id;
        var ct = subscription.Token;
        var job = jobId;
        sending = true;
        notice.Text = "";
        try
        {
            if (action == "check")
            {
                if (batches.SelectedIndex < 0) { notice.Text = "Choose an open batch first."; return; }
                var batch = choices[batches.SelectedIndex].Id;
                var review = await StartReview.CheckAsync(connection.Client, device, batch, ct);
                ct.ThrowIfCancellationRequested();
                if (!await DisplayAlertAsync("Confirm fermentation start", review.Summary, "Start", "Back")) return;
                ct.ThrowIfCancellationRequested();
                await connection.Client.StartAsync(new(device, batch), review.Policy, ct);
            }
            else if (job is Guid id)
            {
                if (action == "cancel" && !await DisplayAlertAsync("Request cancellation?",
                    "An offline controller may continue until it reconnects.", "Request cancellation", "Back")) return;
                ct.ThrowIfCancellationRequested();
                await JobDashboard.ControlAsync(connection.Client, id, action, ct);
            }
            else return;
            if (!ct.IsCancellationRequested) notice.Text = "Request submitted. Check the controller report for execution.";
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (!ct.IsCancellationRequested) notice.Text = JobDashboard.Error(ex);
        }
        finally { sending = false; }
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
        notice.Text = "";
        Show(JobDashboard.From(new(null, "Connecting…")));
        try
        {
            if (refresh)
            {
                var selected = picker.SelectedIndex >= 0 ? devices[picker.SelectedIndex].Id : Guid.Empty;
                var list = await connection.Client.DevicesAsync(limit: 100, ct: ct);
                if (session.CanOperate)
                {
                    var open = await connection.Client.BatchesAsync(limit: 100, ct: ct);
                    ct.ThrowIfCancellationRequested();
                    choices = open.Where(b => b.Status != "completed").ToArray();
                    batches.ItemsSource = choices.Select(b => $"{b.BatchName} · {b.BatchNumber} · {b.CreatedUtc:u}").ToList();
                }
                ct.ThrowIfCancellationRequested();
                devices = list;
                picker.SelectedIndex = -1;
                picker.ItemsSource = list.Select(d => d.Name).ToList();
                if (list.Length == 0) status.Text = "No registered controllers.";
                else picker.SelectedIndex = Math.Max(0, Array.FindIndex(list, d => d.Id == selected));
                return;
            }
            var id = devices[picker.SelectedIndex].Id;
            await foreach (var update in connection.WatchAsync(id, ct))
                if (!ct.IsCancellationRequested) Show(JobDashboard.From(update));
        }
        catch (Exception ex) when (ct.IsCancellationRequested || ex is HttpRequestException or
            OperationCanceledException or System.Text.Json.JsonException)
        {
            if (!ct.IsCancellationRequested) Show(JobDashboard.From(new(null, OperatorConnection.Describe(ex))));
        }
        finally { if (active == current) active = null; }
    }
}
