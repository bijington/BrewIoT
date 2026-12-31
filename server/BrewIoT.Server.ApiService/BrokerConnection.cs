using System.Buffers;
using System.Text.Json;
using BrewIoT.Device.Contracts.V1;
using MQTTnet.Protocol;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MQTTnet;
using MQTTnet.Formatter;

namespace BrewIoT.Server.ApiService;

internal sealed class BrokerConnection(IConfiguration config, ILogger<BrokerConnection> logger, TimeProvider clock)
    : BackgroundService, IHealthCheck
{
    private volatile IMqttClient? current;

    // Delivery success at this boundary only confirms receipt by the broker.
    public async Task PublishCommandAsync(IDeviceCommand command, Guid? activeJob, CancellationToken ct)
    {
        var client = current ?? throw new InvalidOperationException("No active broker connection.");
        MqttWire.ValidateDelivery(command, command.DeviceId, activeJob, clock.GetUtcNow());
        await PublishAsync(client, MqttWire.Encode(command), ct);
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

    async Task RespondAsync(IMqttClient client, HeartbeatResponder responder, MqttApplicationMessage packet, CancellationToken ct)
    {
        if (packet.Payload.Length > MqttWire.ReportLimit) return;
        try
        {
            var pulse = (DeviceHeartbeat)MqttWire.ReadReport(Channel.DeviceHeartbeat, packet.Topic,
                (int)packet.QualityOfServiceLevel, packet.Retain, packet.Payload.ToArray());
            if (responder.Reply(pulse) is { } reply)
                await PublishAsync(client, MqttWire.Encode(reply), ct);
        }
        catch (JsonException)
        {
            logger.LogDebug("Invalid device heartbeat discarded");
        }
        catch (Exception e) when (e is MQTTnet.Exceptions.MqttCommunicationException or IOException
            or OperationCanceledException or TimeoutException)
        {
            logger.LogDebug("Heartbeat response unavailable ({ErrorType})", e.GetType().Name);
        }
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken) =>
        Task.FromResult(current?.IsConnected == true ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Broker disconnected."));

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
            client.ApplicationMessageReceivedAsync += args =>
                RespondAsync(client, responder, args.ApplicationMessage, stoppingToken);
            var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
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
                var subscription = factory.CreateSubscribeOptionsBuilder()
                    .WithTopicFilter(filter => filter.WithTopic(Topics.ServerSubscription(Channel.DeviceHeartbeat))
                        .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)).Build();
                var result = await client.SubscribeAsync(subscription, deadline.Token);
                if (result.Items.Single().ResultCode != MqttClientSubscribeResultCode.GrantedQoS0)
                    throw new IOException("Heartbeat subscription refused.");
                current = client;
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
                logger.LogWarning("MQTT connection failed ({ErrorType})", error.GetType().Name);
            }
            finally { current = null; }
            await Task.Delay(TimeSpan.FromSeconds(backoff * (0.75 + Random.Shared.NextDouble() / 4)), stoppingToken);
            backoff = Math.Min(30, backoff * 2);
        }
    }
}
