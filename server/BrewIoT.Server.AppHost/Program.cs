var builder = DistributedApplication.CreateBuilder(args);
var provider = builder.Configuration["Database:Provider"] ?? "Sqlite";

var devices = (builder.Configuration["Broker:Devices"] ?? "")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(id => Guid.ParseExact(id, "D")).ToArray();
using var certificates = new DevelopmentBroker(devices);
var broker = builder.AddContainer("mosquitto", "eclipse-mosquitto", "2.1.4")
    .WithImageSHA256("fa12172a051310efe5bcb7a6a11b77bd5faacb82cbacd7742aa758bf024fd8e4")
    .WithBindMount(certificates.ServerDirectory, "/run/brewiot", isReadOnly: true)
    .WithArgs("mosquitto", "-c", "/run/brewiot/mosquitto.conf")
    .WithEndpoint(targetPort: 8883, scheme: "mqtts", name: "mqtts");

var profile = builder.Configuration["DOTNET_LAUNCH_PROFILE"] == "http" ? "http" : "https";
var apiService = builder.AddDotnetProject("apiservice", "../BrewIoT.Server.ApiService/BrewIoT.Server.ApiService.csproj",
        options => options.LaunchProfileName = profile)
    .WithEnvironment("Database__Provider", provider)
    .WithEnvironment("Broker__Endpoint", broker.GetEndpoint("mqtts"))
    .WithEnvironment("Broker__Certificates", certificates.ClientDirectory)
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WaitFor(broker);

if (builder.Configuration["Parameters:monitor-reader"] != null)
    apiService.WithEnvironment("Authentication__ReaderToken", builder.AddParameter("monitor-reader", secret: true));

if (builder.Configuration["Parameters:job-operator"] != null)
    apiService.WithEnvironment("Authentication__OperatorToken", builder.AddParameter("job-operator", secret: true));

// Optional isolated smoke receiver. Keep normal metrics on Aspire's configured OTLP endpoint.
if (ushort.TryParse(builder.Configuration["Smoke:MetricsPort"], out var port) && port > 0)
    apiService.WithEnvironment("OTEL_EXPORTER_OTLP_METRICS_ENDPOINT", "http://127.0.0.1:" + port + "/v1/metrics")
        .WithEnvironment("OTEL_EXPORTER_OTLP_METRICS_PROTOCOL", "http/protobuf")
        .WithEnvironment("OTEL_METRIC_EXPORT_INTERVAL", "2000");

if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
    apiService.WithReference(builder.AddConnectionString("BrewDb"));
else if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
{
    var path = builder.Configuration["Database:Directory"] ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BrewIoT", "development");
    if (OperatingSystem.IsWindows())
        Directory.CreateDirectory(path);
    else
        Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    apiService.WithReference(builder.AddSqlite("BrewDb", path, "brewiot.db"));
}
else
    throw new InvalidOperationException("Database:Provider must be Sqlite or Postgres.");

var web = builder.AddDotnetProject("webfrontend", "../BrewIoT.Server.Web/BrewIoT.Server.Web.csproj",
        options => options.LaunchProfileName = profile)
    .WithExternalHttpEndpoints()
    .WithReference(apiService)
    .WithEnvironment("Health__CheckApi", "true")
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WaitFor(apiService);

if (profile == "https")
    web.WithEnvironment("Operator__Api", apiService.GetEndpoint("https"));
else
    apiService.WithEnvironment("Authentication__AllowLoopbackHttp", "true");

await builder.Build().RunAsync();
