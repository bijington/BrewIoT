using Microsoft.Extensions.Diagnostics.HealthChecks;
using BrewIoT.Server.Web;
using BrewIoT.Shared.Models.V1;

var builder = WebApplication.CreateBuilder(args);

// Add service defaults & Aspire components.
builder.AddServiceDefaults();

// Add services to the container.
builder.Services.AddRazorPages();

var preview = builder.Environment.IsDevelopment() && builder.Configuration["Preview:Enabled"] == "true";
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
});
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient<OperatorClient>((services, client) =>
{
    client.BaseAddress = new("https+http://apiservice");
    if (preview)
    {
        var address = new Uri(builder.Configuration["Preview:Api"]!);
        if (address.Host != "127.0.0.1" || address.Scheme != "http")
            throw new InvalidOperationException("Preview requires a local sample API.");
        client.BaseAddress = address;
        client.DefaultRequestHeaders.Authorization = new("Bearer", builder.Configuration["Preview:Token"]);
        return;
    }
    client.Timeout = TimeSpan.FromSeconds(15);
    var session = services.GetRequiredService<IHttpContextAccessor>().HttpContext?.Session;
    if (session?.GetString("token") is string token)
    {
        client.BaseAddress = new("https://apiservice");
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
    }
});

if (builder.Configuration.GetValue<bool>("Health:CheckApi"))
    builder.Services.AddHealthChecks().AddCheck<ApiHealth>("api", timeout: TimeSpan.FromSeconds(5));

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRouting();
app.UseSession();

app.UseAuthorization();

// Only the disposable local development host enables this page.
app.Use(async (context, next) =>
{
    if (context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.RazorPages.PageActionDescriptor>()
        ?.ViewEnginePath == "/Workspace")
    {
        if (!preview || context.Request.Host.Host != "127.0.0.1" ||
            context.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip))
        {
            context.Response.StatusCode = 404;
            return;
        }
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    }
    await next();
});

app.MapDefaultEndpoints();
app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();

internal sealed class ApiHealth(BrewIoT.Shared.Models.V1.OperatorClient client) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken) =>
        await client.IsAliveAsync(cancellationToken) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
}
