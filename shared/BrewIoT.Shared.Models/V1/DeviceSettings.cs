using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace BrewIoT.Shared.Models.V1;

public sealed record DeviceSettings(DeviceDto Device, PolicyDto Policy, DeviceSnapshot Snapshot)
{
    public static async Task<DeviceSettings> LoadAsync(OperatorClient api, Guid id, CancellationToken ct) =>
        new(await api.DeviceAsync(id, ct), await api.PolicyAsync(id, ct), await api.SnapshotAsync(id, ct));

    public string Connection => (Snapshot.Online ? "Online" : "Offline") + " · Last seen " +
        (Snapshot.LastSeenUtc?.ToString("u") ?? "never");

    public string Capabilities => Device.Capabilities is { } c
        ? $"Last reported by {c.Platform} {c.FirmwareVersion} · {c.MinimumC}–{c.MaximumC} °C · Heating {(c.CanHeat ? "yes" : "no")} · Cooling {(c.CanCool ? "yes" : "no")}"
        : "No capabilities reported yet.";

    public string? Blocked => Device.ArchivedUtc != null ? "This controller is archived."
        : Device.ProtocolVersion != 1 ? "Unsupported protocol. Policy configuration requires protocol 1."
        : Snapshot.ActiveJobId != null ? "Policy locked until the active job is resolved."
        : null;

    public int? Applied => Snapshot.Online ? Snapshot.Report?.PolicyRevision : null;
    public string Revisions => $"Requested v{Policy.RevisionNumber} · Acknowledged " +
        (Policy.LastAcknowledgedRevision is int ack ? $"v{ack} at {Policy.AcknowledgedUtc:u}" : "never") +
        " · On device " + (Applied is int revision ? $"v{revision}" : "unknown");

    public string Status => Policy.CommandStatus switch
    {
        "rejected" => "Controller rejected this policy. Review the settings and request a new revision.",
        "expired" => "Request expired. Confirm the settings again.",
        _ when Policy.RevisionNumber == 1 && Policy.LastAcknowledgedRevision == null =>
            "Confirm the default Pause policy or choose Continue before starting a job.",
        _ when Policy.LastAcknowledgedRevision != Policy.RevisionNumber =>
            Snapshot.Online ? "Pending controller acknowledgement." : "Pending until the controller reconnects and is idle.",
        _ when Applied == null => "Acknowledged. Waiting for fresh controller state.",
        _ when Applied != Policy.RevisionNumber => "Revision mismatch. Job start blocked.",
        _ => "Policy confirmed on device."
    };

    public const string Guidance = "Pause stops outputs and freezes progress until resumed. Continue keeps local control within safety limits. A maximum limits total offline time. Restart always requires recovery.";

    public static PolicyEdit Edit(Guid token, string? mode, string? timeout, string? maximum, bool unlimited)
    {
        if (mode is not ("pause" or "continue") || !long.TryParse(timeout, out var seconds))
            throw new ArgumentException("Choose Pause or Continue and enter whole seconds.");
        long? limit = null;
        if (mode == "continue")
        {
            if (unlimited && !string.IsNullOrWhiteSpace(maximum))
                throw new ArgumentException("Clear the maximum before choosing no limit.");
            if (!unlimited)
            {
                if (!long.TryParse(maximum, out var value))
                    throw new ArgumentException("Enter a maximum in seconds or explicitly choose no limit.");
                limit = value;
            }
        }
        return new(token, mode, seconds, limit);
    }

    public static string Error(Exception ex) => ex switch
    {
        ArgumentException => ex.Message,
        HttpRequestException { StatusCode: HttpStatusCode.Conflict } =>
            "Conflict. Refresh the device. Its settings may have changed or a job may be active.",
        HttpRequestException { StatusCode: HttpStatusCode.UnprocessableEntity } =>
            "Check device details and protocol. Loss timeout must be 15–86400 seconds. The maximum must be at least the timeout and at most 2592000 seconds.",
        _ => OperatorConnection.Describe(ex)
    };
}
