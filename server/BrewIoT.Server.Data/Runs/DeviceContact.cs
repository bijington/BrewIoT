namespace BrewIoT.Server.Data.Runs;

// The API connection changes on every resubscription, including after process restart.
public sealed class DeviceContact
{
    public Guid DeviceId { get; set; }
    public Guid ConnectionId { get; set; }
    public Guid BootId { get; set; }
    public Guid SessionId { get; set; }
    public long HeartbeatSequence { get; set; }
    public DateTimeOffset PulseUtc { get; set; }
    public bool Disconnected { get; set; }
    public long StateSequence { get; set; } = -1;
    public DateTimeOffset? StateUtc { get; set; }
    public Guid? StateEventId { get; set; }
    public string? StateJson { get; set; }
    public long ReadingSequence { get; set; } = -1;

    public bool Online(Guid? connection, DateTimeOffset now, TimeSpan timeout) =>
        !Disconnected && ConnectionId == connection && PulseUtc <= now.AddSeconds(5) && now - PulseUtc < timeout;
}
