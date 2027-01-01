using System.Buffers;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Runtime;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace BrewIoT.Device.Mqtt;

// Run on a transport worker. Nothing in this loop owns the regulator's cadence.
public sealed class DeviceConnection
{
    readonly ProfileRunner runner;
    readonly Uri broker;
    readonly string directory;
    readonly TimeProvider time;
    readonly Capabilities capabilities;
    readonly TimeSpan interval;
    readonly MqttClientFactory factory = new();
    int running;
    Telemetry? latest;
    long dropped;
    volatile bool online;

    public long Dropped => Interlocked.Read(ref dropped);
    public bool Online => online;
    public string? LastFailure { get; private set; }
    Guid? serverSession;

    public DeviceConnection(ProfileRunner runner, Uri broker, string directory, string platform,
        string firmware, TimeProvider time, TimeSpan? interval = null)
    {
        if (!broker.IsAbsoluteUri || broker.Scheme != "mqtts" || broker.Port < 1 || broker.UserInfo != "" ||
            broker.Query != "" || broker.Fragment != "" || broker.AbsolutePath != "/")
            throw new ArgumentException("Expected mqtts://host:port.");
        this.runner = runner;
        this.broker = broker;
        this.directory = directory;
        this.time = time;
        this.interval = interval ?? TimeSpan.FromSeconds(10);
        if (this.interval < TimeSpan.FromSeconds(1) || this.interval > TimeSpan.FromSeconds(10))
            throw new ArgumentOutOfRangeException(nameof(interval));
        var limits = runner.Limits;
        capabilities = new(1, runner.DeviceId, platform, firmware, 1, limits.HeatLimit > 0,
            limits.CoolLimit > 0, (decimal)limits.MinimumC, (decimal)limits.MaximumC);
        MqttWire.Encode(capabilities);
    }

    // Latest value wins. Never wait for the broker or replay an offline telemetry backlog.
    public void Offer(Telemetry sample)
    {
        if (sample.DeviceId != runner.DeviceId || sample.BootId != runner.BootId)
            throw new ArgumentException("Wrong device or boot.");
        if (Interlocked.Exchange(ref latest, sample) != null) Interlocked.Increment(ref dropped);
    }

    public async Task RunAsync(CancellationToken ct)
    {
        if (!runner.Networked) throw new InvalidOperationException("A connected runner is required.");
        if (Interlocked.Exchange(ref running, 1) != 0) throw new InvalidOperationException("Already connected.");
        try
        {
            using var ca = X509Certificate2.CreateFromPem(File.ReadAllText(Path.Combine(directory, "ca.pem")));
            using var identity = X509Certificate2.CreateFromPemFile(Path.Combine(directory, "cert.pem"),
                Path.Combine(directory, "key.pem"));
            if (identity.Subject != $"CN={runner.DeviceId:D}" || !identity.HasPrivateKey)
                throw new AuthenticationException("Certificate identity mismatch.");
            var delay = 1;
            while (!ct.IsCancellationRequested)
            {
                var since = time.GetTimestamp();
                try { await SessionAsync(ca, identity, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception e) when (e is MQTTnet.Exceptions.MqttCommunicationException or IOException
                    or TimeoutException or OperationCanceledException or AuthenticationException)
                {
                    LastFailure = e.GetType().Name;
                }
                finally
                {
                    online = false;
                    serverSession = null;
                }
                if (time.GetElapsedTime(since) >= TimeSpan.FromSeconds(30)) delay = 1;
                await Task.Delay(TimeSpan.FromSeconds(delay * (0.75 + Random.Shared.NextDouble() / 4)), ct);
                delay = Math.Min(30, delay * 2);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { Volatile.Write(ref running, 0); }
    }

    async Task SessionAsync(X509Certificate2 ca, X509Certificate2 identity, CancellationToken ct)
    {
        using var session = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var client = factory.CreateMqttClient();
        var id = runner.DeviceId;
        var heartbeat = new HeartbeatChallenge(id, runner.BootId, time);
        var will = MqttWire.LastWill(id, runner.BootId, heartbeat.SessionId);
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(broker.Host, broker.Port).WithProtocolVersion(MqttProtocolVersion.V311)
            .WithCleanSession().WithClientId(id.ToString("D")).WithKeepAlivePeriod(TimeSpan.FromSeconds(10))
            .WithTimeout(TimeSpan.FromSeconds(5))
            .WithTlsOptions(t => t.WithTargetHost(broker.Host)
                .WithTrustChain(new X509Certificate2Collection(ca))
                .WithClientCertificates(new X509Certificate2Collection(identity)))
            .WithWillTopic(will.Topic).WithWillPayload(will.Payload).WithWillRetain(true)
            .WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build();
        var inbox = System.Threading.Channels.Channel.CreateBounded<Publication>(16);
        client.ApplicationMessageReceivedAsync += args =>
        {
            var m = args.ApplicationMessage;
            if (m.Retain || m.Payload.Length > StartJobWire.MaxBytes)
            {
                Interlocked.Increment(ref dropped);
                return Task.CompletedTask;
            }
            if (!inbox.Writer.TryWrite(new(m.Topic, (int)m.QualityOfServiceLevel, m.Retain, m.Payload.ToArray())))
            {
                args.AutoAcknowledge = false;
                session.Cancel();
            }
            return Task.CompletedTask;
        };
        var token = session.Token;
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(token);
        setup.CancelAfter(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(options, setup.Token);
        var subscription = factory.CreateSubscribeOptionsBuilder()
            .WithTopicFilter(f => f.WithTopic(Topics.For(id, Channel.Command))
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce))
            .WithTopicFilter(f => f.WithTopic(Topics.For(id, Channel.ServerHeartbeat))
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)).Build();
        var result = await client.SubscribeAsync(subscription, setup.Token);
        if (!result.Items.Select(i => (int)i.ResultCode).SequenceEqual(new[] { 1, 0 }))
            throw new IOException("Device subscriptions refused.");
        async Task Send(IDeviceMessage message, bool shutdown = false)
        {
            var packet = MqttWire.Encode(message);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(shutdown ? CancellationToken.None : token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            var ack = await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(packet.Topic)
                .WithPayload(packet.Payload).WithRetainFlag(packet.Retain)
                .WithQualityOfServiceLevel((MqttQualityOfServiceLevel)packet.Qos).Build(), deadline.Token);
            if (!ack.IsSuccess) throw new IOException("Publish refused.");
        }

        try
        {
            await Send(new Availability(1, id, runner.BootId, heartbeat.SessionId, true));
            await Send(capabilities);
            long? pulse = null;
            Guid? lastEvent = null;
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            while (client.IsConnected && await timer.WaitForNextTickAsync(token))
            {
                var periodic = pulse == null || time.GetElapsedTime(pulse.Value) >= interval;
                if (periodic)
                {
                    await Send(heartbeat.Next());
                    pulse = time.GetTimestamp();
                }
                var changed = false;
                online = heartbeat.IsFresh(runner.LossTimeout);
                for (var i = 0; i < 16 && inbox.Reader.TryRead(out var packet); i++)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (packet.Topic == Topics.For(id, Channel.ServerHeartbeat))
                        {
                            var reply = (ServerHeartbeat)MqttWire.ReadReport(Channel.ServerHeartbeat, packet.Topic,
                                packet.Qos, packet.Retain, packet.Payload);
                            if (!heartbeat.Accept(reply)) continue;
                            runner.ConfirmHeartbeat();
                            if (!online || serverSession != reply.ServerSessionId)
                            {
                                serverSession = reply.ServerSessionId;
                                lastEvent = null;
                                await Send(capabilities);
                                foreach (var outcome in runner.RecentOutcomes()) await Send(outcome);
                                changed = true;
                            }
                            online = true;
                        }
                        else if (client.IsConnected && heartbeat.IsFresh(runner.LossTimeout))
                        {
                            var outcome = await runner.DispatchAsync(packet, token);
                            if (outcome != null) await Send(outcome);
                            changed = true;
                        }
                    }
                    catch (JsonException) { Interlocked.Increment(ref dropped); }
                }
                if (!online) continue;
                var events = runner.RecentEvents();
                if (events.Length > 0 && events[^1].EventId != lastEvent)
                {
                    if (!await runner.FlushAsync()) throw new IOException("Checkpoint unavailable.");
                    var first = Array.FindIndex(events, e => e.EventId == lastEvent) + 1;
                    foreach (var item in events.Skip(first))
                    {
                        await Send(item);
                        lastEvent = item.EventId;
                    }
                    changed = true;
                }
                if (!periodic && !changed) continue;
                await Send(runner.Snapshot());
                var sample = Interlocked.Exchange(ref latest, null);
                if (sample == null) continue;
                var age = time.GetUtcNow() - sample.SampledUtc;
                if (age < TimeSpan.FromSeconds(-5) || age >= TimeSpan.FromSeconds(30))
                {
                    Interlocked.Increment(ref dropped);
                    continue;
                }
                try { await Send(sample); }
                catch (JsonException) { Interlocked.Increment(ref dropped); }
            }
        }
        finally
        {
            if (ct.IsCancellationRequested && client.IsConnected)
            {
                await Send(new Availability(1, id, runner.BootId, heartbeat.SessionId, false), shutdown: true);
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await client.DisconnectAsync(new MqttClientDisconnectOptions(), deadline.Token);
            }
        }
    }
}
