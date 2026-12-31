using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MQTTnet;
using MQTTnet.Formatter;

namespace BrewIoT.Server.ApiService;

internal sealed class BrokerConnection(IConfiguration config, ILogger<BrokerConnection> logger)
    : BackgroundService, IHealthCheck
{
    private volatile bool connected;

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken) =>
        Task.FromResult(connected ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Broker disconnected."));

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
            var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            client.DisconnectedAsync += _ =>
            {
                connected = false;
                disconnected.TrySetResult();
                return Task.CompletedTask;
            };
            try
            {
                await client.ConnectAsync(options, stoppingToken);
                connected = client.IsConnected;
                logger.LogInformation("MQTT session connected");
                var since = TimeProvider.System.GetTimestamp();
                await disconnected.Task.WaitAsync(stoppingToken);
                if (TimeProvider.System.GetElapsedTime(since) >= TimeSpan.FromSeconds(30)) backoff = 1;
                logger.LogWarning("MQTT session disconnected");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) when (error is MQTTnet.Exceptions.MqttCommunicationException or IOException
                or TimeoutException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
            {
                logger.LogWarning("MQTT connection failed ({ErrorType})", error.GetType().Name);
            }
            finally { connected = false; }
            await Task.Delay(TimeSpan.FromSeconds(backoff * (0.75 + Random.Shared.NextDouble() / 4)), stoppingToken);
            backoff = Math.Min(30, backoff * 2);
        }
    }
}
