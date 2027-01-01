using BrewIoT.Server.Data.Runs;
using System.Buffers;
using System.Text.Json;
using BrewIoT.Device.Contracts.V1;
using MQTTnet.Protocol;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MQTTnet;
using MQTTnet.Formatter;

namespace BrewIoT.Server.ApiService;

internal sealed class BrokerConnection(IConfiguration config, ILogger<BrokerConnection> logger, TimeProvider clock, DispatchStore store, DispatchWorker worker)
    : BackgroundService, IHealthCheck
{
    sealed record Session(IMqttClient Client, Guid Id);
    volatile Session? current;
    public Guid? Connection => current is { Client.IsConnected: true } session ? session.Id : null;
    static readonly Channel[] Reports = Enum.GetValues<Channel>().Where(c => !Topics.Rule(c).FromServer).ToArray();

    // Delivery success at this boundary only confirms receipt by the broker.
    async Task PublishCommandAsync(IMqttClient client, IDeviceCommand command, Guid? activeJob, CancellationToken ct)
    {
        if (current?.Client != client) throw new IOException("Session ended.");
        MqttWire.ValidateDelivery(command, command.DeviceId, activeJob, clock.GetUtcNow());
        using var span = DeviceDiagnostics.Start(command);
        try { await PublishAsync(client, MqttWire.Encode(command), ct); }
        catch
        {
            span?.SetStatus(System.Diagnostics.ActivityStatusCode.Error);
            DeviceDiagnostics.Errors.Add(1, new KeyValuePair<string, object?>("operation", "publish"));
            logger.LogWarning("Publish failed for device {DeviceId} command {CommandId}", command.DeviceId, command.CommandId);
            throw;
        }
    }

    static async Task PublishAsync(IMqttClient client, Publication packet, CancellationToken ct)
    {
        var message = new MqttApplicationMessageBuilder().WithTopic(packet.Topic).WithPayload(packet.Payload)
            .WithQualityOfServiceLevel((MqttQualityOfServiceLevel)packet.Qos).WithRetainFlag(false).Build();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var result = await client.PublishAsync(message, timeout.Token);
        if (!result.IsSuccess) throw new IOException("Broker rejected the publication.");
    }

    async Task ReceiveAsync(IMqttClient client, Guid session, HeartbeatResponder responder,
        MqttApplicationMessageReceivedEventArgs args, TaskCompletionSource disconnected, CancellationToken ct)
    {
        var packet = args.ApplicationMessage;
        if (packet.Payload.Length > MqttWire.ReportLimit || packet.Retain) return;
        try
        {
            var channel = Reports.FirstOrDefault(c => packet.Topic.EndsWith("/" + Topics.Rule(c).Suffix, StringComparison.Ordinal));
            var message = MqttWire.ReadReport(channel, packet.Topic, (int)packet.QualityOfServiceLevel,
                packet.Retain, packet.Payload.ToArray());
            if (message is Telemetry reading)
            {
                worker.Enqueue(session, reading);
                return;
            }
            using var span = DeviceDiagnostics.Start(message);
            if (message is DeviceHeartbeat pulse)
            {
                if (responder.Reply(pulse) is not { } reply) return;
                await PublishAsync(client, MqttWire.Encode(reply), ct);
            }
            if (await store.ReceiveAsync(session, message, packet.Retain,
                (command, job, token) => PublishCommandAsync(client, command, job, token), ct))
                DeviceDiagnostics.Committed(message, clock.GetUtcNow(), logger);
        }
        catch (JsonException)
        {
            logger.LogDebug("Invalid MQTT report discarded");
        }
        catch (Exception e) when (e is MQTTnet.Exceptions.MqttCommunicationException or IOException
            or OperationCanceledException or TimeoutException or System.Data.Common.DbException
            or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            DeviceDiagnostics.Errors.Add(1, new KeyValuePair<string, object?>("operation", "receive"));
            args.AutoAcknowledge = false;
            logger.LogWarning("MQTT processing interrupted ({ErrorType})", e.GetType().Name);
            disconnected.TrySetResult();
        }
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken) =>
        Task.FromResult(Connection.HasValue ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Broker disconnected."));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var endpoint = new Uri(config["Broker:Endpoint"]!, UriKind.Absolute);
        if (endpoint.Scheme != "mqtts" || endpoint.Port < 1 || endpoint.UserInfo.Length != 0)
            throw new InvalidOperationException("Broker endpoint requires mqtts, a host and explicit port.");
        var path = config["Broker:Certificates"] ?? throw new InvalidOperationException("Broker certificates required.");
        using var ca = X509Certificate2.CreateFromPem(File.ReadAllText(Path.Combine(path, "ca.pem")));
        using var identity = X509Certificate2.CreateFromPemFile(Path.Combine(path, "cert.pem"), Path.Combine(path, "key.pem"));
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(endpoint.Host, endpoint.Port)
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithClientId("brewiot-api")
            .WithCleanSession()
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(10))
            .WithTimeout(TimeSpan.FromSeconds(5))
            .WithTlsOptions(tls => tls.WithTargetHost(endpoint.Host)
                .WithTrustChain(new X509Certificate2Collection(ca))
                .WithClientCertificates(new X509Certificate2Collection(identity)))
            .Build();

        var factory = new MqttClientFactory();
        var backoff = 1;
        while (!stoppingToken.IsCancellationRequested)
        {
            using var client = factory.CreateMqttClient();
            var responder = new HeartbeatResponder(clock);
            var session = Guid.NewGuid();
            var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            client.ApplicationMessageReceivedAsync += args =>
                ReceiveAsync(client, session, responder, args, disconnected, stoppingToken);
            client.DisconnectedAsync += _ =>
            {
                current = null;
                disconnected.TrySetResult();
                return Task.CompletedTask;
            };
            try
            {
                await client.ConnectAsync(options, stoppingToken);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                var subscription = factory.CreateSubscribeOptionsBuilder();
                foreach (var channel in Reports)
                    subscription.WithTopicFilter(filter => filter.WithTopic(Topics.ServerSubscription(channel))
                        .WithQualityOfServiceLevel((MqttQualityOfServiceLevel)Topics.Rule(channel).Qos));
                var result = await client.SubscribeAsync(subscription.Build(), deadline.Token);
                if (!result.Items.Select(i => (int)i.ResultCode).SequenceEqual(Reports.Select(c => Topics.Rule(c).Qos)))
                    throw new IOException("Device subscription refused.");
                DeviceDiagnostics.Connections.Add(1);
                current = new Session(client, session);
                logger.LogInformation("MQTT session connected");
                var since = clock.GetTimestamp();
                await disconnected.Task.WaitAsync(stoppingToken);
                if (clock.GetElapsedTime(since) >= TimeSpan.FromSeconds(30)) backoff = 1;
                logger.LogWarning("MQTT session disconnected");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) when (error is MQTTnet.Exceptions.MqttCommunicationException or IOException
                or TimeoutException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
            {
                DeviceDiagnostics.Errors.Add(1, new KeyValuePair<string, object?>("operation", "connect"));
                logger.LogWarning("MQTT connection failed ({ErrorType})", error.GetType().Name);
            }
            finally { current = null; }
            await Task.Delay(TimeSpan.FromSeconds(backoff * (0.75 + Random.Shared.NextDouble() / 4)), stoppingToken);
            backoff = Math.Min(30, backoff * 2);
        }
    }
}
