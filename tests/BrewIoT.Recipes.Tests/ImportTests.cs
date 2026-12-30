using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Data.Legacy;
using BrewIoT.Server.Data.Runs;
using BrewIoT.Server.Recipes;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Legacy = BrewIoT.Server.Data.Models;

namespace BrewIoT.Recipes.Tests;

public partial class RecipeTests
{
    [Theory]
    [InlineData("Unknown", "Data Source=app.db", false)]
    [InlineData("Sqlite", "Data Source=:memory:", false)]
    [InlineData("Sqlite", "Data Source=app.db;Foreign Keys=False", false)]
    [InlineData("Sqlite", "Data Source=app.db", true)]
    [InlineData("Sqlite", "Data Source=/app/app.db", true)]
    [InlineData("Postgres", "Host=localhost", false)]
    public void RejectInvalidConfiguration(string provider, string connection, bool container) =>
        Assert.Throws<InvalidOperationException>(() => new BrewContextFactory(provider, connection, container));

    [Fact]
    public Task SqliteImport() => WithSqlite(ExerciseImport);

    [PostgresFact]
    public Task PostgresImport() => WithPostgres(ExerciseImport);

    static async Task ExerciseImport(BrewContextFactory factory)
    {
        await using var db = factory.CreateDbContext();
        var source = await db.Recipes.SingleAsync();
        source.Version = 7;
        source.Steps.Add(new() { Name = "Hold" });
        db.RecipeSteps.Add(new() { Name = "Orphan" });
        db.Devices.Add(new() { Name = "Old board", DeviceType = Legacy.DeviceType.Meadow });
        await db.SaveChangesAsync();
        await db.Database.MigrateAsync();
        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();
        Assert.False(await db.Set<RecipeVersion>().AnyAsync());

        async Task<ImportReport> Import()
        {
            await using var context = factory.CreateDbContext();
            return await LegacyImporter.ImportAsync(context, new Clock());
        }

        var first = await Import();
        Assert.Equal(2, first.Imported);
        Assert.Contains("missing parent", Assert.Single(first.Review));
        var draft = await db.Set<RecipeVersion>().Include(v => v.Profile).SingleAsync();
        Assert.Equal(RevisionStatus.Draft, draft.Status);
        Assert.Null(draft.Profile);
        Assert.Contains("Hold", draft.Notes);
        Assert.Contains("version 7", draft.Notes);
        Assert.Equal(2, await db.RecipeSteps.CountAsync());
        var device = await db.Set<Controller>().SingleAsync();
        Assert.Equal("Meadow", device.Platform);
        Assert.Equal(0, device.ProtocolVersion);
        Assert.Null((await db.Set<DevicePolicy>().SingleAsync()).AcknowledgedUtc);
        Assert.False(await db.Set<OutboxCommand>().AnyAsync());

        var repeat = await Import();
        Assert.Equal((0, 2), (repeat.Imported, repeat.Unchanged));
        Assert.Equal(draft.RecipeId, (await db.Set<LegacyMapping>().SingleAsync(m => m.SourceTable == "Recipes")).TargetId);
        (await db.Recipes.SingleAsync()).Version++;
        await db.SaveChangesAsync();
        var changed = await Import();
        Assert.Contains(changed.Review, r => r.Contains("source changed"));
        Assert.Equal(1, await db.Set<RecipeVersion>().CountAsync());
        Assert.Equal(2, await db.Set<LegacyMapping>().CountAsync());
    }
}
