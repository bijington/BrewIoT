using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace BrewIoT.Server.ApiService.V1;

internal sealed class OperatorAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.IsHttps && (!configuration.GetValue<bool>("Authentication:AllowLoopbackHttp") ||
            Context.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip)))
            return Task.FromResult(AuthenticateResult.Fail("HTTPS required."));
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());

        var supplied = Encoding.UTF8.GetBytes(header[7..]);
        foreach (var role in new[] { "Operator", "Reader" })
        {
            var secret = configuration[$"Authentication:{role}Token"];
            if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32 ||
                !CryptographicOperations.FixedTimeEquals(supplied, Encoding.UTF8.GetBytes(secret))) continue;
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
        return Task.FromResult(AuthenticateResult.Fail("Invalid credential."));
    }
}
