using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BrewIoT.Server.Data.Contexts;

public sealed class BrewContextFactory : IDbContextFactory<BrewContext>
{
    readonly Func<BrewContext> create;

    public BrewContextFactory(string provider, string connection, bool inContainer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connection);
        if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            var sqlite = new SqliteConnectionStringBuilder(connection);
            var file = sqlite.DataSource;
            if (string.IsNullOrWhiteSpace(file) || file == ":memory:" || file.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                || sqlite.Mode is SqliteOpenMode.Memory or SqliteOpenMode.ReadOnly || sqlite.ForeignKeys == false)
                throw new InvalidOperationException("BrewDb requires a writable SQLite file with foreign keys enabled.");
            if (inContainer && !IsMounted(file))
                throw new InvalidOperationException("Container SQLite requires an absolute BrewDb path on a mounted data directory.");
            sqlite.ForeignKeys = true;
            var options = new DbContextOptionsBuilder<BrewContext>().UseSqlite(sqlite.ConnectionString).Options;
            create = () => new BrewContext(options);
        }
        else if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
        {
            var postgres = new NpgsqlConnectionStringBuilder(connection);
            if (string.IsNullOrWhiteSpace(postgres.Host) || string.IsNullOrWhiteSpace(postgres.Database))
                throw new InvalidOperationException("Postgres BrewDb requires Host and Database.");
            var options = new DbContextOptionsBuilder<PostgresBrewContext>().UseNpgsql(postgres.ConnectionString).Options;
            create = () => new PostgresBrewContext(options);
        }
        else
            throw new InvalidOperationException("Database:Provider must be Sqlite or Postgres.");
    }

    public BrewContext CreateDbContext() => create();

    static bool IsMounted(string file)
    {
        const string mounts = "/proc/self/mountinfo";
        if (!Path.IsPathFullyQualified(file) || !File.Exists(mounts)) return false;
        var full = Path.GetFullPath(file);
        if (new FileInfo(full).LinkTarget != null) return false;
        for (var dir = Directory.GetParent(full); dir != null; dir = dir.Parent)
            if (dir.LinkTarget != null) return false;

        // Exclude the container root layer and volatile mounts. Use the innermost mount.
        var match = File.ReadLines(mounts).Select(line => line.Split(' '))
            .Where(parts => parts[4] != "/" && full.StartsWith(parts[4] + "/", StringComparison.Ordinal))
            .OrderByDescending(parts => parts[4].Length).FirstOrDefault();
        return match != null && match[Array.IndexOf(match, "-") + 1] is not ("tmpfs" or "ramfs" or "overlay");
    }
}
