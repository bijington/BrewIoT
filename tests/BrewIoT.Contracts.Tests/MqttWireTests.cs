using System.Text;
using System.Text.Json;
using BrewIoT.Device.Contracts.V1;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class MqttWireTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(10);
    readonly Guid device = Guid.NewGuid();
    readonly Guid job = Guid.NewGuid();
    readonly Guid boot = Guid.NewGuid();

    [Fact]
    public void AllReportTopicsHaveExactDeliveryAndIdentityRules()
    {
        var session = Guid.NewGuid();
        var challenge = Guid.NewGuid();
        (Channel Channel, string Suffix, int Qos, bool Retain, IDeviceMessage Report)[] samples =
        [
            (Channel.Availability, "availability", 1, true, new Availability(1, device, boot, session, true)),
            (Channel.Capabilities, "capabilities", 1, true, new Capabilities(1, device, "pi", "1.0.0", 1, true, true, -2, 35)),
            (Channel.State, "state", 1, true, new DeviceState(1, device, boot, Guid.NewGuid(), 2, Now, "running", 1, job, null, 0, 0)),
            (Channel.Telemetry, "telemetry", 0, false, new Telemetry(1, device, boot, 3, Now, job, null, null, -0.125m, 20, 0, 1234, 1)),
            (Channel.DeviceHeartbeat, "heartbeat/device", 0, false, new DeviceHeartbeat(1, device, boot, session, 1, challenge, Now)),
            (Channel.ServerHeartbeat, "heartbeat/server", 0, false, new ServerHeartbeat(1, device, boot, session, 1, challenge, Now, Guid.NewGuid())),
            (Channel.Acknowledgement, "acknowledgement", 1, false, new Acknowledgement(1, Guid.NewGuid(), device, boot, job, false, "busy", 1, Now)),
            (Channel.Event, "event", 1, false, new DeviceEvent(1, device, boot, Guid.NewGuid(), 1, Now, job, null, "started", null))
        ];
        foreach (var (channel, suffix, qos, retain, report) in samples)
        {
            var p = MqttWire.Encode(report);
            Assert.Equal(($"brew/v1/devices/{device:D}/{suffix}", qos, retain), (p.Topic, p.Qos, p.Retain));
            Assert.Equal(report, MqttWire.ReadReport(channel, p.Topic, qos, retain, p.Payload));
            Assert.Equal(report, MqttWire.ReadReport(channel, p.Topic, qos, false, p.Payload));
            Assert.Throws<JsonException>(() => MqttWire.ReadReport(channel, Topics.For(Guid.NewGuid(), channel), qos, retain, p.Payload));
            Assert.Throws<JsonException>(() => MqttWire.ReadReport(channel, p.Topic, 1 - qos, retain, p.Payload));
            if (!retain) Assert.Throws<JsonException>(() => MqttWire.ReadReport(channel, p.Topic, qos, true, p.Payload));
        }
        var will = MqttWire.LastWill(device, boot, session);
        Assert.Equal(new Availability(1, device, boot, session, false),
            MqttWire.ReadReport(Channel.Availability, will.Topic, 1, true, will.Payload));
    }

    [Fact]
    public void EveryCommandRequiresFreshTimeMatchingTopicAndNonRetainedDelivery()
    {
        var end = Now.AddMinutes(1);
        IDeviceCommand[] commands =
        [
            new StartJobCommand(1, "startJob", Guid.NewGuid(), device, job, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                1, Now, end, [new(1, "Ferment", "fermentation", 18, 0.25m, "auto", "fromTarget", 600, 0)]),
            new ConfigurePolicyCommand(1, "configurePolicy", Guid.NewGuid(), device, Now, end, 1, "pause", 30),
            .. new[] { "pauseJob", "resumeJob", "cancelJob" }.Select(type =>
                new ControlCommand(1, type, Guid.NewGuid(), device, Now, end, job)),
            .. new[] { "requestState", "resetFault" }.Select(type =>
                new ControlCommand(1, type, Guid.NewGuid(), device, Now, end))
        ];
        foreach (var cmd in commands)
        {
            var packet = MqttWire.Encode(cmd);
            Assert.Equal(($"brew/v1/devices/{device:D}/command", 1, false), (packet.Topic, packet.Qos, packet.Retain));
            var active = (cmd as ControlCommand)?.JobId;
            IDeviceCommand Receive(DateTimeOffset? utc, bool retained = false, int qos = 1) =>
                MqttWire.ReadCommand(device, active, utc, packet.Topic, qos, retained, packet.Payload);
            Assert.Equal(cmd.CommandId, Receive(Now).CommandId);
            Assert.Equal(packet.Payload, MqttWire.Encode(Receive(end.AddTicks(-1))).Payload);
            Assert.Throws<JsonException>(() => Receive(Now, true));
            Assert.Throws<JsonException>(() => Receive(Now, qos: 0));
            Assert.Throws<JsonException>(() => Receive(null));
            Assert.Throws<JsonException>(() => Receive(Now.AddTicks(-1)));
            Assert.Throws<JsonException>(() => Receive(end));
            Assert.Throws<JsonException>(() => MqttWire.ReadCommand(Guid.NewGuid(), active, Now, packet.Topic, 1, false, packet.Payload));
            if (cmd.Type is not ("requestState" or "resetFault"))
                Assert.Throws<JsonException>(() => MqttWire.ReadCommand(device, Guid.NewGuid(), Now, packet.Topic, 1, false, packet.Payload));
        }
    }

    [Fact]
    public void InvalidFramesAreRejectedBeforeUse()
    {
        var request = new ControlCommand(1, "requestState", Guid.NewGuid(), device, Now, Now.AddMinutes(1));
        var packet = MqttWire.Encode(request);
        var valid = Encoding.UTF8.GetString(packet.Payload);
        foreach (var invalid in new[] { "{", "null", "[]", "{}", valid.Replace("requestState", "heat"),
            valid.Replace("schemaVersion\":1", "schemaVersion\":2"), valid.Replace("schemaVersion\":1", "schemaVersion\":1,\"schemaVersion\":1"),
            valid.Insert(1, "\"relay\":1,"), valid.Replace("Z\"", "+01:00\""), valid.Replace(device.ToString(), boot.ToString()) })
            Assert.ThrowsAny<JsonException>(() => MqttWire.ReadCommand(device, null, Now, packet.Topic, 1, false, Encoding.UTF8.GetBytes(invalid)));
        foreach (var topic in new[] { packet.Topic + "/", packet.Topic.Replace("/v1/", "/v2/"), "brew/v1/devices/+/command", packet.Topic.ToUpperInvariant() })
            Assert.Throws<JsonException>(() => MqttWire.ReadCommand(device, null, Now, topic, 1, false, packet.Payload));
        Assert.Throws<JsonException>(() => MqttWire.ReadCommand(device, null, Now, packet.Topic, 1, false, new byte[32769]));
        Assert.Throws<JsonException>(() => MqttWire.ReadReport(Channel.Telemetry, Topics.For(device, Channel.Telemetry), 0, false, new byte[4097]));
        Assert.Throws<JsonException>(() => MqttWire.Encode(new ConfigurePolicyCommand(1, "configurePolicy", Guid.NewGuid(), device, Now, Now.AddMinutes(1), 1, "pause", 30, 45)));
        Assert.Throws<JsonException>(() => MqttWire.Encode(new Telemetry(1, device, boot, 1, Now, null, null, 2, null, 12, 10001, 0, 0)));
    }

    sealed class Clock : TimeProvider
    {
        public long Seconds { get; set; }
        public override DateTimeOffset GetUtcNow() => Now.AddSeconds(Seconds);
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    [Fact]
    public void OnlyCurrentSingleUseChallengeRefreshesLocalMonotonicDeadline()
    {
        var clock = new Clock();
        var client = new HeartbeatChallenge(device, boot, clock);
        var server = new HeartbeatResponder(clock);
        var first = client.Next();
        var reply = server.Reply(first)!;
        Assert.Null(server.Reply(first));
        Assert.False(client.Accept(reply with { Challenge = Guid.NewGuid() }));
        Assert.False(client.Accept(reply with { BootId = Guid.NewGuid() }));
        Assert.False(client.Accept(reply with { Sequence = 2 }));
        Assert.True(client.Accept(reply));
        clock.Seconds = 5;
        Assert.False(client.Accept(reply));
        var pending = server.Reply(client.Next())!;
        Assert.False(new HeartbeatChallenge(device, boot, clock).Accept(pending));
        clock.Seconds = 15;
        Assert.False(client.Accept(pending));
        clock.Seconds = 29;
        Assert.True(client.IsFresh(TimeSpan.FromSeconds(30)));
        clock.Seconds = 30;
        Assert.False(client.IsFresh(TimeSpan.FromSeconds(30)));
        Assert.Null(new HeartbeatResponder(clock).Reply(first));
        Assert.True(client.Accept(new HeartbeatResponder(clock).Reply(client.Next())!));
    }
}
