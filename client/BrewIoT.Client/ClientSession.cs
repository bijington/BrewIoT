using BrewIoT.Shared.Models.V1;

namespace BrewIoT.Client;

public sealed class ClientSession : IDisposable
{
    const string StorageKey = "brewiot.connection.v1";
    public OperatorConnection? Connection { get; private set; }
    public bool CanOperate { get; private set; }

    public async Task<bool> RestoreAsync(CancellationToken ct)
    {
        var stored = await SecureStorage.Default.GetAsync(StorageKey);
        if (stored == null) return false;
        var parts = stored.Split('\n');
        if (parts.Length != 2) throw new ArgumentException("Invalid saved connection.");
        await ConnectAsync(parts[0], parts[1], false, ct);
        return true;
    }

    public async Task ConnectAsync(string address, string token, bool save, CancellationToken ct)
    {
        var candidate = new OperatorConnection(address, token);
        try
        {
            var role = await candidate.Client.SessionAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (save)
                await SecureStorage.Default.SetAsync(StorageKey, candidate.Address.AbsoluteUri + "\n" + token);
            Connection?.Dispose();
            Connection = candidate;
            CanOperate = role.CanOperate;
        }
        catch
        {
            candidate.Dispose();
            throw;
        }
    }

    public void Configure(HttpClient http) =>
        (Connection ?? throw new InvalidOperationException("Sign in first.")).Configure(http);

    public void Forget()
    {
        Dispose();
        SecureStorage.Default.Remove(StorageKey);
    }

    public void Dispose()
    {
        Connection?.Dispose();
        Connection = null;
        CanOperate = false;
    }
}
