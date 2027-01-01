using BrewIoT.Shared.Models.V1;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class DeviceSettingsTests
{
    static readonly Guid Id = Guid.NewGuid();
    static readonly DeviceDto Device = new(Id, "Cellar", "Pi", "1", 1, null, null, 0,
        new(true, false, 2, 28, "Pi", "1"));
    static readonly PolicyDto Policy = new(Id, 2, "pause", 30, null, 2, DateTimeOffset.UnixEpoch, Guid.NewGuid(), "accepted");
    static readonly DeviceSnapshot Live = new(Id, true, DateTimeOffset.UnixEpoch, null, null,
        new(Guid.NewGuid(), 1, DateTimeOffset.UnixEpoch, "idle", null, null, 0, 0, 2), null);

    [Fact]
    public void ConfirmationNeedsBothAcknowledgementAndFreshMatchingState()
    {
        var settings = new DeviceSettings(Device, Policy, Live);
        Assert.Contains("confirmed", settings.Status);
        Assert.Contains("Cooling no", settings.Capabilities);
        Assert.Contains("mismatch", (settings with { Snapshot = Live with { Report = Live.Report! with { PolicyRevision = 1 } } }).Status);
        var offline = settings with { Snapshot = Live with { Online = false } };
        Assert.Null(offline.Applied);
        Assert.Contains("Waiting", offline.Status);
        var pending = settings with { Policy = Policy with { LastAcknowledgedRevision = 1, CommandStatus = "sent" } };
        Assert.Contains("Pending", pending.Status);
        Assert.Contains("rejected", (pending with { Policy = pending.Policy with { CommandStatus = "rejected" } }).Status);
        Assert.Contains("active job", (settings with { Snapshot = Live with { ActiveJobId = Guid.NewGuid() } }).Blocked);
        Assert.Contains("Unsupported", (settings with { Device = Device with { ProtocolVersion = 2 } }).Blocked);
    }

    [SessionFact]
    public async Task SharedPolicyExchangesSettingsWithRazor()
    {
        using var session = new OperatorConnection(Environment.GetEnvironmentVariable("BREWIOT_EDITOR_API")!,
            Environment.GetEnvironmentVariable("BREWIOT_EDITOR_TOKEN")!);
        var api = session.Client;
        var device = Assert.Single(await api.DevicesAsync(), d => d.Name == "Vessel");
        var settings = await DeviceSettings.LoadAsync(api, device.Id, default);
        Assert.False(settings.Snapshot.Online);
        Assert.Equal(2, settings.Policy.RevisionNumber);
        Assert.Equal(900, settings.Policy.ContinueMaxOfflineSeconds);
        var edit = DeviceSettings.Edit(settings.Policy.ConcurrencyToken, "pause", "45", null, false);
        var result = await api.RequestPolicyAsync(device.Id, edit);
        Assert.Equal(3, result.RevisionNumber);
        Assert.Null(result.LastAcknowledgedRevision);
    }

    [Fact]
    public void UnlimitedContinuationIsAnExplicitChoice()
    {
        var token = Policy.ConcurrencyToken;
        Assert.Throws<ArgumentException>(() => DeviceSettings.Edit(token, "continue", "30", "", false));
        Assert.Throws<ArgumentException>(() => DeviceSettings.Edit(token, "continue", "30", "60", true));
        Assert.Equal(new PolicyEdit(token, "continue", 30, null), DeviceSettings.Edit(token, "continue", "30", "", true));
        Assert.Equal(new PolicyEdit(token, "continue", 30, 60), DeviceSettings.Edit(token, "continue", "30", "60", false));
        Assert.Null(DeviceSettings.Edit(token, "pause", "30", "60", false).ContinueMaxOfflineSeconds);
    }
}
