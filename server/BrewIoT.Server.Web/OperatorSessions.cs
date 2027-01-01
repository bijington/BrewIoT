using BrewIoT.Shared.Models.V1;
using Microsoft.Extensions.Caching.Memory;
using System.Security.Claims;

namespace BrewIoT.Server.Web;

public sealed class OperatorSessions : IDisposable
{
    readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 256 });
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    public ClaimsPrincipal Create(OperatorConnection connection, bool canOperate)
    {
        var key = Guid.NewGuid().ToString("N");
        cache.Set(key, connection, new MemoryCacheEntryOptions()
            .SetSize(1).SetAbsoluteExpiration(Lifetime)
            .RegisterPostEvictionCallback((_, value, _, _) => ((OperatorConnection)value!).Dispose()));
        return new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, key),
            new Claim(ClaimTypes.Role, canOperate ? "Operator" : "Reader")], "Cookies"));
    }

    public OperatorConnection? Find(ClaimsPrincipal? principal) =>
        principal?.FindFirstValue(ClaimTypes.NameIdentifier) is { } id ? cache.Get<OperatorConnection>(id) : null;

    public void Remove(ClaimsPrincipal principal)
    {
        if (principal.FindFirstValue(ClaimTypes.NameIdentifier) is { } id) cache.Remove(id);
    }

    public void Dispose() => cache.Dispose();
}
