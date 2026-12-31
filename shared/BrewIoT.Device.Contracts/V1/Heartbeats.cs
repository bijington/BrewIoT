namespace BrewIoT.Device.Contracts.V1;

// One instance per clean device connection. Only the transport loop accesses this state.
public sealed class HeartbeatChallenge(Guid deviceId, Guid bootId, TimeProvider clock)
{
    public Guid SessionId { get; } = Guid.NewGuid();
    private long sequence;
    private long sent;
    private long? confirmed;
    private Guid challenge;
    private static readonly TimeSpan MaxReplyDelay = TimeSpan.FromSeconds(10);

    public DeviceHeartbeat Next()
    {
        sent = clock.GetTimestamp();
        challenge = Guid.NewGuid();
        return new(1, deviceId, bootId, SessionId, checked(++sequence), challenge, clock.GetUtcNow());
    }

    public bool Accept(ServerHeartbeat reply)
    {
        if (reply.SchemaVersion != 1 || reply.DeviceId != deviceId || reply.BootId != bootId ||
            reply.SessionId != SessionId || reply.ServerSessionId == Guid.Empty || reply.Sequence != sequence ||
            challenge == Guid.Empty || reply.Challenge != challenge || clock.GetElapsedTime(sent) >= MaxReplyDelay)
            return false;

        challenge = Guid.Empty;
        confirmed = clock.GetTimestamp();
        return true;
    }

    public bool IsFresh(TimeSpan timeout) => confirmed is long last && clock.GetElapsedTime(last) < timeout;
}

// MQTT callbacks are serialized per connection. A response is proof of API reachability
// to the challenging controller, never permission to start or resume a job.
public sealed class HeartbeatResponder(TimeProvider clock)
{
    private readonly Guid serverSession = Guid.NewGuid();
    private readonly Dictionary<(Guid Device, Guid Session), (long Sequence, long Seen)> sessions = [];
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(30);

    public ServerHeartbeat? Reply(DeviceHeartbeat heartbeat)
    {
        var now = clock.GetUtcNow();
        if (heartbeat.Timestamp > now.AddSeconds(5) || now - heartbeat.Timestamp >= Window) return null;
        var key = (heartbeat.DeviceId, heartbeat.SessionId);
        if (sessions.TryGetValue(key, out var last))
        {
            if (heartbeat.Sequence <= last.Sequence) return null;
        }
        else if (sessions.Count >= 1024)
        {
            foreach (var entry in sessions)
                if (clock.GetElapsedTime(entry.Value.Seen) >= Window + TimeSpan.FromSeconds(5))
                    sessions.Remove(entry.Key);
            if (sessions.Count >= 1024) return null;
        }
        sessions[key] = (heartbeat.Sequence, clock.GetTimestamp());
        return new(1, heartbeat.DeviceId, heartbeat.BootId, heartbeat.SessionId, heartbeat.Sequence,
            heartbeat.Challenge, now, serverSession);
    }
}
