using System.Buffers;
using System.Security.Cryptography.X509Certificates;
using System.Security.Authentication;
using BrewIoT.Device.Contracts.V1;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using Xunit;
using Topic = BrewIoT.Device.Contracts.V1.Channel;

namespace BrewIoT.Contracts.Tests;

// These identities only exist inside the isolated AppHost smoke run.
public sealed class BrokerTests
{
    sealed class LiveFactAttribute : FactAttribute
    {
        public LiveFactAttribute(string phase)
        {
            if (Environment.GetEnvironmentVariable("BREWIOT_MQTT_PHASE") != phase)
                Skip = "Run scripts/smoke-aspire.py against its private broker.";
        }
    }

    static Guid Device(int index) => Guid.Parse(Environment.GetEnvironmentVariable("BREWIOT_MQTT_IDS")!.Split(',')[index]);
    static readonly MqttClientFactory Factory = new();

    sealed class Peer : IDisposable
    {
        readonly IMqttClient client = Factory.CreateMqttClient();
        readonly X509Certificate2 authority;
        readonly X509Certificate2 certificate;
        readonly System.Threading.Channels.Channel<MqttApplicationMessage> inbox =
            System.Threading.Channels.Channel.CreateBounded<MqttApplicationMessage>(32);
        readonly MqttClientOptions options;

        public Peer(Guid? device, Publication? will = null, string? targetHost = null)
        {
            var host = new Uri(Environment.GetEnvironmentVariable("BREWIOT_MQTT_ENDPOINT")!);
            Assert.True(host.IsLoopback);
            var folder = Environment.GetEnvironmentVariable("BREWIOT_MQTT_ROOT")!;
            var path = device.HasValue ? Path.Combine(folder, "devices", device.Value.ToString("D")) : Path.Combine(folder, "client");
            authority = X509Certificate2.CreateFromPem(File.ReadAllText(Path.Combine(path, "ca.pem")));
            certificate = X509Certificate2.CreateFromPemFile(Path.Combine(path, "cert.pem"), Path.Combine(path, "key.pem"));
            var builder = new MqttClientOptionsBuilder().WithTcpServer(host.Host, host.Port)
                .WithProtocolVersion(MqttProtocolVersion.V311).WithCleanSession().WithClientId(Guid.NewGuid().ToString("N"))
                .WithTlsOptions(t => t.WithTargetHost(targetHost ?? host.Host).WithTrustChain(new X509Certificate2Collection(authority))
                    .WithClientCertificates(new X509Certificate2Collection(certificate)));
            if (will != null)
                builder.WithWillTopic(will.Topic).WithWillPayload(will.Payload).WithWillRetain(will.Retain)
                    .WithWillQualityOfServiceLevel((MqttQualityOfServiceLevel)will.Qos);
            options = builder.Build();
            client.ApplicationMessageReceivedAsync += e =>
            {
                if (!inbox.Writer.TryWrite(e.ApplicationMessage)) inbox.Writer.TryComplete(new IOException("Inbox overflow"));
                return Task.CompletedTask;
            };
        }

        public Task Connect(CancellationToken ct) => client.ConnectAsync(options, ct);

        public async Task Listen(Guid id, Topic channel, CancellationToken ct)
        {
            var subscription = Factory.CreateSubscribeOptionsBuilder()
                .WithTopicFilter(f => f.WithTopic(Topics.For(id, channel))
                    .WithQualityOfServiceLevel((MqttQualityOfServiceLevel)Topics.Rule(channel).Qos)).Build();
            await client.SubscribeAsync(subscription, ct);
        }

        public Task Send(Publication packet, CancellationToken ct) =>
            client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(packet.Topic).WithPayload(packet.Payload)
                .WithQualityOfServiceLevel((MqttQualityOfServiceLevel)packet.Qos).WithRetainFlag(packet.Retain).Build(), ct);

        public async Task Expect(Publication expected, CancellationToken ct, bool retained = false)
        {
            var received = await inbox.Reader.ReadAsync(ct);
            Assert.Equal(expected.Topic, received.Topic);
            Assert.Equal(expected.Qos, (int)received.QualityOfServiceLevel);
            Assert.Equal(retained, received.Retain);
            Assert.Equal(expected.Payload, received.Payload.ToArray());
        }

        public async Task<IDeviceCommand> ReceiveCommand(Guid device, CancellationToken ct)
        {
            var packet = await inbox.Reader.ReadAsync(ct);
            return MqttWire.ReadCommand(device, null, DateTimeOffset.UtcNow, packet.Topic,
                (int)packet.QualityOfServiceLevel, packet.Retain, packet.Payload.ToArray());
        }

        public async Task<ServerHeartbeat> ReceiveHeartbeat(CancellationToken ct)
        {
            var packet = await inbox.Reader.ReadAsync(ct);
            return (ServerHeartbeat)MqttWire.ReadReport(Topic.ServerHeartbeat, packet.Topic,
                (int)packet.QualityOfServiceLevel, packet.Retain, packet.Payload.ToArray());
        }

        public void Dispose()
        {
            client.Dispose();
            certificate.Dispose();
            authority.Dispose();
        }
    }

    [LiveFact("echo")]
    public async Task AuthenticatedApiEchoesOnlyValidHeartbeats()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        var id = Device(0);
        using (var wrongHost = new Peer(id, targetHost: "wrong-host.invalid"))
        {
            var error = await Record.ExceptionAsync(() => wrongHost.Connect(ct));
            Assert.NotNull(error);
            Assert.True(error is AuthenticationException || error.InnerException is AuthenticationException,
                $"Expected TLS authentication failure, got {error.GetType().Name} / {error.InnerException?.GetType().Name}.");
        }
        using var peer = new Peer(id);
        await peer.Connect(ct);
        await peer.Listen(id, Topic.ServerHeartbeat, ct);
        var challenge = new HeartbeatChallenge(id, Guid.NewGuid(), TimeProvider.System);
        var pulse = MqttWire.Encode(challenge.Next());
        await peer.Send(pulse with { Payload = "{"u8.ToArray() }, ct);
        await peer.Send(pulse with { Payload = MqttWire.Encode(challenge.Next() with { DeviceId = Device(1) }).Payload }, ct);
        await peer.Send(pulse, ct);
        var reply = await peer.ReceiveHeartbeat(ct);
        Assert.False(challenge.Accept(reply)); // Superseded locally.
        await peer.Send(pulse, ct);
        await peer.Send(MqttWire.Encode(challenge.Next()), ct);
        Assert.True(challenge.Accept(await peer.ReceiveHeartbeat(ct)));
    }

    [LiveFact("simulator")]
    public async Task SimulatorPublishesReports()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var id = Device(2);
        using var peer = new Peer(id);
        await peer.Connect(deadline.Token);
        var simulator = new BrewIoT.Device.Simulator.SimulatedDevice(id, DateTimeOffset.UtcNow);
        while (simulator.Link.TryRead(out var report))
            await peer.Send(MqttWire.Encode(report), deadline.Token);
    }

    [LiveFact("dispatch")]
    public async Task DispatchFromPrivateOutbox()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = deadline.Token;
        var id = Device(0);
        var boot = Guid.NewGuid();
        using var peer = new Peer(id);
        await peer.Connect(ct);
        await peer.Listen(id, Topic.Command, ct);
        var pulse = new HeartbeatChallenge(id, boot, TimeProvider.System);
        await peer.Send(MqttWire.Encode(pulse.Next()), ct);
        Assert.Equal("requestState", (await peer.ReceiveCommand(id, ct)).Type);
        var idle = new DeviceState(1, id, boot, Guid.NewGuid(), 1, DateTimeOffset.UtcNow, "idle", 1, null, null, 0, 0);
        await peer.Send(MqttWire.Encode(idle), ct);
        var start = Assert.IsType<StartJobCommand>(await peer.ReceiveCommand(id, ct));
        var ack = new Acknowledgement(1, start.CommandId, id, boot, start.JobId, true, "ok", 2, DateTimeOffset.UtcNow);
        var report = new DeviceEvent(1, id, boot, Guid.NewGuid(), 1, DateTimeOffset.UtcNow, start.JobId, null, "started", null);
        for (var i = 0; i < 2; i++)
        {
            await peer.Send(MqttWire.Encode(ack), ct);
            await peer.Send(MqttWire.Encode(report), ct);
        }
        await peer.Send(MqttWire.Encode(idle with { Sequence = 2, EventId = Guid.NewGuid(), JobId = start.JobId,
            Status = "running", Timestamp = DateTimeOffset.UtcNow }), ct);
        await peer.Send(MqttWire.Encode(new Telemetry(1, id, boot, 1, DateTimeOffset.UtcNow,
            start.JobId, null, 19m, null, 20m, 0, 0, 0)), ct);
    }

    [LiveFact("isolation")]
    public async Task TopicIsolationLastWillAndCleanReconnect()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = timeout.Token;
        var a = Device(0);
        var b = Device(1);
        var boot = Guid.NewGuid();
        var session = Guid.NewGuid();
        var offline = MqttWire.LastWill(a, boot, session);
        // The API process is stopped for this phase. Use only the test host's ephemeral API identity.
        using var server = new Peer(null);
        using var second = new Peer(b);
        await server.Connect(ct);
        await second.Connect(ct);
        await server.Listen(a, Topic.Availability, ct);
        await server.Listen(b, Topic.Availability, ct);
        await second.Listen(b, Topic.Command, ct);
        await second.Listen(a, Topic.Command, ct);
        var now = DateTimeOffset.UtcNow;
        Publication Request(Guid id) => MqttWire.Encode(new ControlCommand(1, "requestState", Guid.NewGuid(),
            id, now, now.AddMinutes(1)));
        using (var first = new Peer(a, offline))
        {
            await first.Connect(ct);
            await first.Listen(a, Topic.Command, ct);
            var online = MqttWire.Encode(new Availability(1, a, boot, session, true));

            // Each prohibited publish is followed by an authorized marker. No timing sleeps.
            await first.Send(MqttWire.Encode(new Availability(1, b, boot, session, true)), ct);
            await first.Send(online, ct);
            await server.Expect(online, ct);
            await first.Send(Request(a), ct);
            await first.Send(Request(b), ct);
            var own = Request(a);
            await server.Send(own, ct);
            await first.Expect(own, ct);
            var marker = Request(b);
            await server.Send(marker, ct);
            await second.Expect(marker, ct);
        }

        await server.Expect(offline, ct);
        await server.Listen(a, Topic.Availability, ct);
        await server.Expect(offline, ct, retained: true);
        await server.Send(Request(a), ct);
        using var reconnect = new Peer(a);
        await reconnect.Connect(ct);
        await reconnect.Listen(a, Topic.Command, ct);
        var fresh = Request(a);
        await server.Send(fresh, ct);
        await reconnect.Expect(fresh, ct);
    }
}
