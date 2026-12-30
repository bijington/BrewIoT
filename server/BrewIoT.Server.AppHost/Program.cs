var builder = DistributedApplication.CreateBuilder(args);

var provider = builder.Configuration["Database:Provider"] ?? "Sqlite";

var apiService = builder.AddDotnetProject("apiservice", "../BrewIoT.Server.ApiService/BrewIoT.Server.ApiService.csproj")
    .WithEnvironment("Database__Provider", provider);

if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
    apiService.WithReference(builder.AddConnectionString("BrewDb"));
else if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
    apiService.WithReference(builder.AddSqlite("BrewDb"));
else
    throw new InvalidOperationException("Database:Provider must be Sqlite or Postgres.");

builder.AddDotnetProject("webfrontend", "../BrewIoT.Server.Web/BrewIoT.Server.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithReference(apiService);

builder.Build().Run();
