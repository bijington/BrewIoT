using BrewIoT.Server.ApiService;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using BrewIoT.Server.ApiService.V1;
using Microsoft.AspNetCore.Authentication;
using BrewIoT.Server.Data.Contexts;
using Microsoft.EntityFrameworkCore;
using BrewIoT.Server.Data.Legacy;
using BrewIoT.Server.Data.Recipes;
using BrewIoT.Server.Data.Runs;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.AddServiceDefaults();

var connectionString = builder.Configuration.GetConnectionString("BrewDb")
    ?? throw new InvalidOperationException("ConnectionStrings:BrewDb is required.");
var provider = builder.Configuration["Database:Provider"] ?? "Sqlite";
var container = Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") is "true" or "1"
    || File.Exists("/.dockerenv") || File.Exists("/run/.containerenv");
IDbContextFactory<BrewContext> databaseFactory = new BrewContextFactory(provider, connectionString, container);
builder.Services.AddSingleton(databaseFactory);
builder.Services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<BrewContext>>().CreateDbContext());
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<RecipeStore>();
builder.Services.AddScoped<RunStore>();
var freshness = builder.Configuration.GetValue("Broker:HeartbeatTimeoutSeconds", 30);
if (freshness is < 10 or > 300) throw new InvalidOperationException("Heartbeat timeout outside 10–300 seconds.");
var retention = builder.Configuration.GetValue("History:RetentionDays", 90);
if (retention is < 1 or > 3650) throw new InvalidOperationException("History retention outside 1–3650 days.");
builder.Services.AddSingleton(new MonitoringSettings(TimeSpan.FromSeconds(freshness), TimeSpan.FromDays(retention)));
builder.Services.AddSingleton<HistoryStore>();
builder.Services.AddSingleton<Snapshots>();
builder.Services.AddHostedService<MonitoringWorker>();
builder.Services.AddSignalR(options => options.MaximumReceiveMessageSize = 4096);
builder.Services.AddSingleton(sp => new DispatchStore(databaseFactory, sp.GetRequiredService<TimeProvider>(),
    TimeSpan.FromSeconds(freshness)));

builder.Services.AddHealthChecks().AddAsyncCheck("database", async ct =>
{
    await using var db = await databaseFactory.CreateDbContextAsync(ct);
    // A missing SQLite file can still pass a connection-only check.
    await db.Set<BrewIoT.Server.Recipes.BeerRecipe>().AnyAsync(ct);
    return HealthCheckResult.Healthy();
}, timeout: TimeSpan.FromSeconds(4));
if (builder.Configuration["Broker:Endpoint"] != null)
{
    builder.Services.AddSingleton<BrokerConnection>();
    builder.Services.AddSingleton<DispatchWorker>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<DispatchWorker>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<BrokerConnection>());
    builder.Services.AddHealthChecks().AddCheck<BrokerConnection>("mqtt");
}

builder.Services.AddControllers();
builder.Services.AddAuthentication("Bearer").AddScheme<AuthenticationSchemeOptions, OperatorAuthentication>("Bearer", null);
builder.Services.AddAuthorization();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    var json = options.SerializerOptions;
    json.RespectNullableAnnotations = true;
    json.RespectRequiredConstructorParameters = true;
    json.AllowDuplicateProperties = false;
    json.UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow;
    json.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict;
});
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

await using var app = builder.Build();

// Apply migrations on startup
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<BrewContext>();
    var ct = app.Lifetime.ApplicationStopping;
    await dbContext.Database.MigrateAsync(ct);
    if (args.Contains("--import-legacy"))
    {
        var report = await LegacyImporter.ImportAsync(dbContext, TimeProvider.System, ct);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(report));
        Environment.ExitCode = report.Review.Count == 0 ? 0 : 2;
        return;
    }
    if (args.Contains("--migrate-only")) return;
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.MapOperatorApi();
app.MapHub<MonitoringHub>(BrewIoT.Shared.Models.V1.Monitoring.HubPath).RequireAuthorization();

app.MapDefaultEndpoints();
app.MapControllers().RequireAuthorization(policy => policy.RequireRole("Operator"));

await app.RunAsync();
