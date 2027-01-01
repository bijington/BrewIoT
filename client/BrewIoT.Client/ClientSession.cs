using BrewIoT.Shared.Models.V1;

namespace BrewIoT.Client;

internal sealed class ConnectionStorageException(Exception inner) : Exception("Secure storage unavailable.", inner);

public sealed class ClientSession : IDisposable
{
    const string StorageKey = "brewiot.connection.v1";
    public OperatorConnection? Connection { get; private set; }
    public bool Remembered { get; private set; }
    public bool CanOperate { get; private set; }

    public async Task<bool> RestoreAsync(CancellationToken ct)
    {
        string? stored;
        try { stored = await SecureStorage.Default.GetAsync(StorageKey); }
        catch (Exception ex) { throw new ConnectionStorageException(ex); }
        if (stored == null) return false;
        var parts = stored.Split('\n');
        if (parts.Length != 2) throw new ArgumentException("Invalid saved connection.");
        await ConnectAsync(parts[0], parts[1], false, ct);
        Remembered = true;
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
            {
                try { await SecureStorage.Default.SetAsync(StorageKey, candidate.Address.AbsoluteUri + "\n" + token); }
                catch (Exception ex) { throw new ConnectionStorageException(ex); }
            }
            Remembered = save;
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
