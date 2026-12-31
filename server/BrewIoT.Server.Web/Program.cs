using Microsoft.Extensions.Diagnostics.HealthChecks;
using BrewIoT.Server.Web;

var builder = WebApplication.CreateBuilder(args);

// Add service defaults & Aspire components.
builder.AddServiceDefaults();

// Add services to the container.
builder.Services.AddSingleton<OperatorSessions>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddAuthentication("Cookies").AddCookie("Cookies", options =>
{
    options.LoginPath = "/SignIn";
    options.AccessDeniedPath = "/SignIn";
    options.Cookie.Name = "__Host-BrewIoT";
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.SlidingExpiration = false;
    options.ExpireTimeSpan = OperatorSessions.Lifetime;
    options.Events.OnValidatePrincipal = context =>
    {
        if (context.HttpContext.RequestServices.GetRequiredService<OperatorSessions>().Find(context.Principal) == null)
            context.RejectPrincipal();
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization(options => options.AddPolicy("Operate", rule => rule.RequireRole("Operator")));
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AuthorizeFolder("/Devices", "Operate");
    options.Conventions.AuthorizeFolder("/Recipes", "Operate");
    options.Conventions.AllowAnonymousToPage("/SignIn");
    options.Conventions.AllowAnonymousToPage("/Workspace");
    options.Conventions.AllowAnonymousToPage("/SampleRecipes");
});

var preview = builder.Environment.IsDevelopment() && builder.Configuration["Preview:Enabled"] == "true";
builder.Services.AddHttpClient<BrewIoT.Shared.Models.V1.OperatorClient>(client =>
{
    client.BaseAddress = new("https+http://apiservice");
    if (!preview) return;
    var address = new Uri(builder.Configuration["Preview:Api"]!);
    if (address.Host != "127.0.0.1" || address.Scheme != "http")
        throw new InvalidOperationException("Preview requires a local sample API.");
    client.BaseAddress = address;
    client.DefaultRequestHeaders.Authorization = new("Bearer", builder.Configuration["Preview:Token"]);
});

builder.Services.AddHttpClient<DeviceApiClient>((services, client) =>
{
    var principal = services.GetRequiredService<IHttpContextAccessor>().HttpContext?.User;
    var session = services.GetRequiredService<OperatorSessions>().Find(principal)
        ?? throw new InvalidOperationException("Session required.");
    session.Configure(client);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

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

app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (!context.Request.IsHttps && path != "/health" && path != "/alive" &&
        !(preview && (path.StartsWithSegments("/Workspace") || path.StartsWithSegments("/css") ||
          path.StartsWithSegments("/js") || path.StartsWithSegments("/lib"))))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    await next();
});

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

// Only the disposable local development host enables this page.
app.Use(async (context, next) =>
{
    if (context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.RazorPages.PageActionDescriptor>()
        ?.ViewEnginePath is "/Workspace" or "/SampleRecipes")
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
