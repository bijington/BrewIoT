var builder = DistributedApplication.CreateBuilder(args);

var sqlite = builder.AddSqlite("BrewDb");

var apiService = builder.AddDotnetProject("apiservice", "../BrewIoT.Server.ApiService/BrewIoT.Server.ApiService.csproj")
    .WithReference(sqlite);

builder.AddDotnetProject("webfrontend", "../BrewIoT.Server.Web/BrewIoT.Server.Web.csproj")
    .WithExternalHttpEndpoints()
    .WithReference(apiService);

builder.Build().Run();
