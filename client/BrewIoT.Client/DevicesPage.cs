using BrewIoT.Shared.Models.V1;

namespace BrewIoT.Client;

public sealed class DevicesPage : OperatorPage
{
    int offset;

    public DevicesPage(OperatorClient api) : base(api) => Title = "Devices";

    protected override string Describe(Exception error) => DeviceSettings.Error(error);
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RunAsync(ct => ListAsync(offset, ct));
    }

    async Task ListAsync(int start, CancellationToken ct)
    {
        var devices = await Api.DevicesAsync(start, ct: ct);
        offset = start;
        Body.Clear();
        Body.Add(Heading("Controllers"));
        Body.Add(ActionButton("Refresh", token => ListAsync(offset, token)));
        foreach (var item in devices)
        {
            Body.Add(ActionButton(item.Name, token => ShowAsync(item.Id, token)));
            Body.Add(new Label { Text = $"{item.Platform} · {item.FirmwareVersion} · Last seen {item.LastSeenUtc?.ToString("u") ?? "never"}" });
        }
        if (start > 0) Body.Add(ActionButton("Previous", token => ListAsync(start - 25, token)));
        if (devices.Length == 25) Body.Add(ActionButton("Next", token => ListAsync(start + 25, token)));

        Body.Add(Heading("Register controller"));
        var name = new Entry { Placeholder = "Name", MaxLength = 200 };
        var platform = new Picker { ItemsSource = new[] { "RaspberryPi", "Simulator", "Meadow" }, SelectedIndex = 0 };
        var firmware = new Entry { Placeholder = "Firmware version", MaxLength = 200 };
        var protocol = new Entry { Text = "1", Keyboard = Keyboard.Numeric };
        Body.Add(name);
        Body.Add(platform);
        Body.Add(firmware);
        Body.Add(new Label { Text = "Protocol version" });
        Body.Add(protocol);
        Body.Add(ActionButton("Register", async token =>
        {
            if (!int.TryParse(protocol.Text, out var version) || version < 1)
                throw new ArgumentException("Enter a positive protocol version.");
            var device = await Api.RegisterAsync(new(name.Text?.Trim() ?? "", (string)platform.SelectedItem,
                firmware.Text?.Trim() ?? "", version), token);
            await ShowAsync(device.Id, token);
        }));
    }

    async Task ShowAsync(Guid id, CancellationToken ct)
    {
        var settings = await DeviceSettings.LoadAsync(Api, id, ct);
        var device = settings.Device;
        var policy = settings.Policy;
        Body.Clear();
        Body.Add(ActionButton("All devices", token => ListAsync(offset, token)));
        Body.Add(Heading(device.Name));
        Body.Add(new Label { Text = $"{device.Platform} · Firmware {device.FirmwareVersion} · Protocol {device.ProtocolVersion}" });
        Body.Add(new Entry { Text = id.ToString(), IsReadOnly = true });
        Body.Add(new Label { Text = "Use this ID on the controller. Install broker credentials locally." });
        Body.Add(new Label { Text = settings.Connection });
        Body.Add(new Label { Text = settings.Capabilities });
        Body.Add(Heading("Offline policy"));
        Body.Add(new Label { Text = settings.Revisions });
        Body.Add(new Label { Text = settings.Status, FontAttributes = FontAttributes.Bold });
        Body.Add(ActionButton("Refresh status", token => ShowAsync(id, token)));
        Body.Add(new Label { Text = DeviceSettings.Guidance });
        if (settings.Blocked is string reason) Body.Add(new Label { Text = reason });
        else
        {
            var mode = new Picker { ItemsSource = new[] { "Pause", "Continue" }, SelectedIndex = policy.LossMode == "pause" ? 0 : 1 };
            var timeout = new Entry { Text = policy.LossTimeoutSeconds.ToString(), Keyboard = Keyboard.Numeric };
            var maximum = new Entry { Text = policy.ContinueMaxOfflineSeconds?.ToString(), Keyboard = Keyboard.Numeric };
            var unlimited = new Switch { IsToggled = mode.SelectedIndex == 1 && policy.ContinueMaxOfflineSeconds == null };
            Body.Add(mode);
            Body.Add(new Label { Text = "Loss timeout (seconds)" });
            Body.Add(timeout);
            Body.Add(new Label { Text = "Maximum offline seconds for Continue" });
            Body.Add(maximum);
            Body.Add(new Label { Text = "Continue without an offline time limit" });
            Body.Add(unlimited);
            Body.Add(ActionButton("Confirm and request policy", async token =>
            {
                var edit = DeviceSettings.Edit(policy.ConcurrencyToken, mode.SelectedIndex == 0 ? "pause" : "continue",
                    timeout.Text, maximum.Text, unlimited.IsToggled);
                await Api.RequestPolicyAsync(id, edit, token);
                await ShowAsync(id, token);
            }));
        }
        var name = new Entry { Text = device.Name, MaxLength = 200 };
        Body.Add(name);
        Body.Add(ActionButton("Rename", async token =>
        {
            await Api.RenameAsync(id, new(device.Version, name.Text?.Trim() ?? ""), token);
            await ShowAsync(id, token);
        }));
        Body.Add(ActionButton("Archive", async token =>
        {
            if (!await DisplayAlertAsync("Archive controller?", device.Name, "Archive", "Cancel")) return;
            await Api.ArchiveDeviceAsync(id, device.Version, token);
            await ListAsync(0, token);
        }));
        await Scroll.ScrollToAsync(0, 0, false);
    }
}
