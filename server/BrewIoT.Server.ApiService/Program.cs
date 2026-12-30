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
builder.Services.AddSingleton<IDbContextFactory<BrewContext>>(new BrewContextFactory(provider, connectionString, container));
builder.Services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<BrewContext>>().CreateDbContext());
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<RecipeStore>();
builder.Services.AddScoped<RunStore>();

builder.Services.AddControllers();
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

app.UseAuthorization();

app.MapControllers();

await app.RunAsync();
