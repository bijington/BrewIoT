using System.Buffers;
using BrewIoT.Device.Core;
using BrewIoT.Device.Runtime;
using BrewIoT.Device.Mqtt;
using BrewIoT.Device.Simulator;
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

        public async Task<IDeviceMessage> ReceiveReport(Topic channel, CancellationToken ct)
        {
            var packet = await inbox.Reader.ReadAsync(ct);
            return MqttWire.ReadReport(channel, packet.Topic, (int)packet.QualityOfServiceLevel,
                packet.Retain, packet.Payload.ToArray());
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

    static DeviceConnection Connection(ProfileRunner runner, Guid certificateId)
    {
        var endpoint = new Uri(Environment.GetEnvironmentVariable("BREWIOT_MQTT_ENDPOINT")!);
        Assert.True(endpoint.IsLoopback);
        var root = Environment.GetEnvironmentVariable("BREWIOT_MQTT_ROOT")!;
        return new(runner, endpoint, Path.Combine(root, "devices", certificateId.ToString("D")),
            "Simulator", "1.0", TimeProvider.System, TimeSpan.FromSeconds(1));
    }

    // Speed up the plant and stage timers while preserving real command expiry and report timestamps.
    sealed class LiveClock(SimulationClock simulation) : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
        public TimeSpan MonotonicElapsed => simulation.MonotonicElapsed;
    }

    [LiveFact("simulator")]
    public async Task SimulatorPublishesReports()
    {
        var stop = Environment.GetEnvironmentVariable("BREWIOT_MQTT_STOP")!;
        await SimulateBoot(stop, true);
        if (File.Exists(stop + ".restart")) await SimulateBoot(stop, false);
    }

    static async Task SimulateBoot(string stop, bool first)
    {
        var id = Device(2);
        var clock = new SimulationClock(DateTimeOffset.UtcNow);
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var plant = new ThermalPlant(clock);
        var controller = new LocalController(new LiveClock(clock), plant, plant, new HysteresisRegulator(0.2),
            new SimulatedWatchdog(clock),
            new ControlLimits(-5, 40, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(20), default, default, 1, 1));
        await using var runner = await ProfileRunner.OpenConnectedAsync(id, controller, new FileStateStore(stop + ".checkpoint"));
        await Assert.ThrowsAsync<AuthenticationException>(() => Connection(runner, Device(1)).RunAsync(default));
        var link = Connection(runner, id);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var session = link.RunAsync(deadline.Token);
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
            do
            {
                if (session.IsCompleted) throw new IOException("Device exited early.");
                clock.Advance(elapsed.Elapsed * 4 - clock.MonotonicElapsed);
                plant.Failure = File.Exists(stop + ".fault") ? SensorFailure.Missing : SensorFailure.None;
                runner.Tick();
                var valid = plant.TryReadLatest(out var reading);
                link.Offer(runner.Reading(valid ? decimal.Round((decimal)reading.Celsius, 3) : null, 21));
            } while (!File.Exists(stop) && !(first && File.Exists(stop + ".restart")) &&
                await timer.WaitForNextTickAsync(deadline.Token));
        }
        finally
        {
            deadline.Cancel();
            await session;
        }
    }

    [LiveFact("retry")]
    public async Task LostAcknowledgementIsReplayed()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = deadline.Token;
        var id = Device(3);
        var clock = new SimulationClock(DateTimeOffset.UtcNow);
        var plant = new ThermalPlant(clock);
        var controller = new LocalController(clock, plant, plant, new HysteresisRegulator(0.2),
            new SimulatedWatchdog(clock), new ControlLimits(-5, 40, TimeSpan.FromSeconds(30),
                TimeSpan.FromSeconds(20), default, default, 1, 1));
        await using var runner = await ProfileRunner.OpenConnectedAsync(id, controller, new MemoryStateStore());
        using var server = new Peer(null);
        await server.Connect(ct);
        await server.Listen(id, Topic.DeviceHeartbeat, ct);
        var link = Connection(runner, id);
        var session = link.RunAsync(ct);
        try
        {
            var pulse = (DeviceHeartbeat)await server.ReceiveReport(Topic.DeviceHeartbeat, ct);
            await server.Send(MqttWire.Encode(new HeartbeatResponder(TimeProvider.System).Reply(pulse)!), ct);
            var now = clock.UtcNow;
            var policy = new ConfigurePolicyCommand(1, "configurePolicy", Guid.NewGuid(), id,
                now, now.AddMinutes(1), 1, "pause", 15);
            await server.Send(MqttWire.Encode(policy), ct);
            while (runner.Snapshot().PolicyRevision != 1) await Task.Delay(25, ct);
            var start = new StartJobCommand(1, "startJob", Guid.NewGuid(), id, Guid.NewGuid(), Guid.NewGuid(),
                Guid.NewGuid(), Guid.NewGuid(), 1, now, now.AddMinutes(1),
                [new(1, "Test", "fermentation", 21, 0.5m, "heat", "fromStageStart", 600, 0)]);
            await server.Send(MqttWire.Encode(start), ct);
            // No ACK subscription on the first delivery. Rejoin with a clean server session.
            while (runner.Status.Phase != JobPhase.Holding) await Task.Delay(25, ct);
            Assert.True(await runner.FlushAsync());
            var original = runner.RecentOutcomes().Single(a => a.JobId == start.JobId);
            Assert.True(original.Accepted);
            clock.Advance(TimeSpan.FromSeconds(3));
            runner.Tick();
            using var retry = new Peer(null);
            await retry.Connect(ct);
            await retry.Listen(id, Topic.Acknowledgement, ct);
            await retry.Send(MqttWire.Encode(start), ct);
            Assert.Equal(original, await retry.ReceiveReport(Topic.Acknowledgement, ct));
            Assert.Equal(TimeSpan.FromSeconds(3), runner.Status.Held);
            Assert.Single(runner.RecentEvents(), e => e.EventType == "starting");

            // A new API session must also receive the original journal in order without a command.
            await retry.Listen(id, Topic.Event, ct);
            await retry.Listen(id, Topic.DeviceHeartbeat, ct);
            var next = (DeviceHeartbeat)await retry.ReceiveReport(Topic.DeviceHeartbeat, ct);
            await retry.Send(MqttWire.Encode(new HeartbeatResponder(TimeProvider.System).Reply(next)!), ct);
            Assert.Equal(runner.RecentOutcomes()[0], await retry.ReceiveReport(Topic.Acknowledgement, ct));
            Assert.Equal(original, await retry.ReceiveReport(Topic.Acknowledgement, ct));
            foreach (var item in runner.RecentEvents())
                Assert.Equal(item, await retry.ReceiveReport(Topic.Event, ct));

            // Keep the TLS broker connected and stop answering challenges.
            clock.Advance(TimeSpan.FromSeconds(15));
            runner.Tick();
            Assert.Equal(JobPhase.Paused, runner.Status.Phase);
            using var recovery = new Peer(null);
            await recovery.Connect(ct);
            await recovery.Listen(id, Topic.DeviceHeartbeat, ct);
            var challenge = (DeviceHeartbeat)await recovery.ReceiveReport(Topic.DeviceHeartbeat, ct);
            await recovery.Send(MqttWire.Encode(new HeartbeatResponder(TimeProvider.System).Reply(challenge)!), ct);
            await recovery.Send(MqttWire.Encode(new ControlCommand(1, "resumeJob", Guid.NewGuid(), id,
                clock.UtcNow, clock.UtcNow.AddMinutes(1), start.JobId)), ct);
            while (runner.Status.Phase == JobPhase.Paused) await Task.Delay(25, ct);
            Assert.Equal(JobPhase.Reaching, runner.Status.Phase);
            Assert.Equal(TimeSpan.FromSeconds(3), runner.Status.Held);
        }
        finally
        {
            deadline.Cancel();
            await session;
        }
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
