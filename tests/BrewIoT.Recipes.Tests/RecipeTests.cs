using System.Text.Json;
using System.Text.Json.Nodes;
using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Data.Recipes;
using BrewIoT.Server.Recipes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace BrewIoT.Recipes.Tests;

public partial class RecipeTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddTicks(123456789);
    readonly BeerRecipe recipe = new() { Name = "Amber", CreatedUtc = Now, UpdatedUtc = Now };

    sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now.AddHours(1);
    }

    RecipeVersion Minimal() => new() { RecipeId = recipe.Id, RevisionNumber = 1, Name = recipe.Name, CreatedUtc = Now };

    RecipeVersion Complete()
    {
        var mash = new RecipeProcessStep { Order = 1, Phase = ProcessPhase.Mash, Name = "Infusion",
            TargetC = 66.123m, VolumeMl = 13000, DurationSeconds = 3600, Instructions = "Stir" };
        var primary = new FermentationStep { Order = 1, Name = "Primary", Phase = FermentationPhase.Fermentation,
            TargetC = 19.123m, DurationSeconds = 604800, ToleranceC = 0.125m, ControlMode = ControlMode.Auto,
            TimingMode = TimingMode.FromTarget, StabilisationSeconds = 30, ReachTimeoutSeconds = 7200 };
        var sugar = new RecipeIngredient { Order = 7, Name = "Sugar", Category = IngredientCategory.Other,
            AdditionStage = AdditionStage.Packaging, Other = new() { Quantity = 85.123456m, Unit = OtherUnit.Gram, Purpose = "Prime" } };
        return Minimal() with
        {
            Description = "Test beer", Notes = "Manual", RecipeType = RecipeType.PartialMash,
            StyleName = "Amber", StyleGuide = "House", StyleCode = "A", Author = "Brewer",
            BatchVolumeMl = 20000, BoilVolumeMl = 25000, BoilDurationSeconds = 3600,
            MashEfficiencyPercent = 71.222m, BrewhouseEfficiencyPercent = 65.001m,
            TargetOriginalGravity = 1.05321m, TargetFinalGravity = 1.01009m, TargetAbvPercent = 5.432m,
            TargetIbu = 35.001m, TargetColourEbc = 16.234m, CarbonationVolumesCo2 = 2.123m, TargetMashPh = 5.345m,
            ProcessSteps = [mash, new() { Order = 2, Phase = ProcessPhase.Boil, Name = "Boil" },
                new() { Order = 3, Phase = ProcessPhase.Packaging, Name = "Bottle" }],
            Profile = new() { Name = "Ale", Notes = "Test", Steps = [primary,
                primary with { Id = Guid.NewGuid(), Order = 2, Phase = FermentationPhase.ColdCrash,
                    Name = "Crash", TargetC = -0.123m, ControlMode = ControlMode.Cool, TimingMode = TimingMode.FromStageStart }] },
            Packaging = new() { Method = PackagingMethod.Bottle, PrimingIngredientId = sugar.Id,
                PackagedVolumeMl = 18000, TargetCarbonationVolumesCo2 = 2.321m, ConditioningTemperatureC = 21.234m,
                ConditioningDurationSeconds = 604800, Notes = "Glass" },
            TargetWater = new() { CalciumMgPerL = 45.123m, MagnesiumMgPerL = 5, SodiumMgPerL = 2,
                ChlorideMgPerL = 22, SulfateMgPerL = 65, BicarbonateMgPerL = 30, Notes = "Soft" },
            Ingredients =
            [
                new() { Order = 1, Category = IngredientCategory.Fermentable, Name = "Malt", Supplier = "Local",
                    ProductCode = "P1", Notes = "Crushed", AdditionStage = AdditionStage.Mash, ProcessStepId = mash.Id,
                    Fermentable = new() { MassGrams = 3500.123m, Type = FermentableType.Grain, ColourEbc = 8.123m, ExtractPotentialPercent = 80 } },
                new() { Order = 2, Category = IngredientCategory.Fermentable, Name = "DME", AdditionStage = AdditionStage.Boil,
                    Fermentable = new() { MassGrams = 500, Type = FermentableType.Extract } },
                new() { Order = 3, Category = IngredientCategory.Hop, Name = "Cascade", AdditionStage = AdditionStage.Fermentation,
                    FermentationStepId = primary.Id, AdditionTimingSeconds = 120, TimingReference = TimingReference.AfterStart,
                    Hop = new() { MassGrams = 42.123m, Form = HopForm.Pellet, AlphaAcidPercent = 6.789m, DryHopContactSeconds = 3600 } },
                new() { Order = 4, Category = IngredientCategory.Yeast, Name = "Ale", AdditionStage = AdditionStage.Fermentation,
                    Yeast = new() { Strain = "A", Manufacturer = "Lab", Form = YeastForm.Dry, Quantity = 1.123456m,
                        QuantityUnit = YeastUnit.Package, AttenuationPercent = 75, RecommendedMinC = 16, RecommendedMaxC = 22, PitchTemperatureC = 18 } },
                new() { Order = 5, Category = IngredientCategory.Water, Name = "Tap", AdditionStage = AdditionStage.Mash,
                    Water = new() { VolumeMl = 13000, SourceName = "Well", CalciumMgPerL = 30.123m, MagnesiumMgPerL = 2,
                        SodiumMgPerL = 3, ChlorideMgPerL = 12, SulfateMgPerL = 50, BicarbonateMgPerL = 21, Ph = 7.123m } },
                new() { Order = 6, Category = IngredientCategory.Salt, Name = "Gypsum", AdditionStage = AdditionStage.Mash,
                    Other = new() { Quantity = 2.123456m, Unit = OtherUnit.Gram } },
                sugar
            ]
        };
    }

    [Fact]
    public void RejectInvalidInputs()
    {
        var v = Complete();
        void Reject(RecipeVersion invalid) => Assert.Throws<ArgumentException>(() => RecipeRules.Validate(invalid));
        Reject(v with { TargetOriginalGravity = 1.000001m });
        Reject(v with { TargetFinalGravity = 21474.83648m });
        Reject(v with { TargetMashPh = 15 });
        Reject(v with { TargetIbu = decimal.MaxValue });
        Reject(v with { Id = Guid.Empty });
        Reject(v with { Name = " " });
        Reject(v with { CreatedUtc = Now.ToOffset(TimeSpan.FromHours(1)) });
        Reject(v with { Profile = null });
        Reject(v with { Packaging = v.Packaging! with { PrimingIngredientId = Guid.NewGuid() } });
        var grain = v.Ingredients[0];
        foreach (var invalid in new[]
        {
            grain with { Order = 2 }, grain with { Category = IngredientCategory.Hop },
            grain with { Fermentable = null }, grain with { Hop = v.Ingredients[2].Hop },
            grain with { AdditionTimingSeconds = 10 }, grain with { TimingReference = TimingReference.BeforeEnd },
            grain with { ProcessStepId = Guid.NewGuid() }, grain with { FermentationStepId = v.Profile!.Steps[0].Id },
            grain with { Fermentable = grain.Fermentable! with { MassGrams = 1.0001m } }
        })
            Reject(v with { Ingredients = [invalid, .. v.Ingredients.Skip(1)] });

        var yeast = v.Ingredients[3].Yeast!;
        foreach (var invalid in new[] { yeast with { QuantityUnit = (YeastUnit)55 }, yeast with { RecommendedMinC = 25 },
            yeast with { Quantity = 1.0000001m }, yeast with { AttenuationPercent = 101 } })
        {
            v.Ingredients[3] = v.Ingredients[3] with { Yeast = invalid };
            Reject(v);
        }
    }

    [Fact]
    public Task Sqlite() => WithSqlite(Exercise);

    static async Task WithSqlite(Func<BrewContextFactory, Task> exercise)
    {
        var path = Path.GetTempFileName();
        try
        {
            var factory = new BrewContextFactory("Sqlite", $"Data Source={path};Pooling=False", false);
            await using var db = factory.CreateDbContext();
            await db.GetService<IMigrator>().MigrateAsync("20251112192245_InitialCreate");
            db.Recipes.Add(new() { Name = "Legacy" });
            await db.SaveChangesAsync();
            await exercise(factory);
            Assert.Equal("Legacy", (await db.Recipes.AsNoTracking().SingleAsync()).Name);
        }
        finally { File.Delete(path); }
    }

    sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BREWIOT_TEST_POSTGRES")))
                Skip = "Set BREWIOT_TEST_POSTGRES to a disposable PostgreSQL database.";
        }
    }

    [PostgresFact]
    public Task Postgres() => WithPostgres(Exercise);

    static async Task WithPostgres(Func<BrewContextFactory, Task> exercise)
    {
        var schema = $"recipe_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("BREWIOT_TEST_POSTGRES"))
            { SearchPath = schema, Pooling = false };
        var factory = new BrewContextFactory("Postgres", connection.ConnectionString, false);
        await using var db = factory.CreateDbContext();
        // Identifiers cannot be SQL parameters. Only use the locally generated UUID above.
        using var builder = new NpgsqlCommandBuilder();
        var identifier = builder.QuoteIdentifier(schema);
        var create = $"CREATE SCHEMA {identifier}";
        var drop = $"DROP SCHEMA {identifier} CASCADE";
        await db.Database.ExecuteSqlRawAsync(create);
        try
        {
            await db.GetService<IMigrator>().MigrateAsync("20261230152716_PostgresInitial");
            db.Recipes.Add(new() { Name = "Legacy" });
            await db.SaveChangesAsync();
            await exercise(factory);
            Assert.Equal("Legacy", (await db.Recipes.AsNoTracking().SingleAsync()).Name);
        }
        finally { await db.Database.ExecuteSqlRawAsync(drop); }
    }

    static void Same(RecipeVersion expected, RecipeVersion actual) =>
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected), JsonSerializer.SerializeToNode(actual)));

    async Task Exercise(BrewContextFactory factory)
    {
        await using var db = factory.CreateDbContext();
        await db.Database.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());
        var store = new RecipeStore(factory, new Clock());
        var v = Complete();
        await store.AddDraftAsync(v, recipe);
        Same(v, await store.ReadAsync(v.Id));
        Assert.Equal(recipe, await db.Set<BeerRecipe>().SingleAsync());

        await Assert.ThrowsAsync<ArgumentException>(() => store.EditProfileAsync(v.Id, v.ConcurrencyToken, null));
        Same(v, await store.ReadAsync(v.Id));
        var steps = v.Profile!.Steps;
        var edited = v.Profile with { Steps = [steps[1] with { Order = 1 }, steps[0] with { Order = 2, TargetC = 20.001m }] };
        var token = await store.EditProfileAsync(v.Id, v.ConcurrencyToken, edited);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => store.PublishAsync(v.Id, v.ConcurrencyToken));
        var published = await store.PublishAsync(v.Id, token);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => store.EditProfileAsync(v.Id, published, edited));
        Same(v with { Profile = edited, Status = RevisionStatus.Published, PublishedUtc = Now.AddHours(1),
            ConcurrencyToken = published }, await store.ReadAsync(v.Id));

        var minimal = Minimal() with { RevisionNumber = 2 };
        await store.AddDraftAsync(minimal);
        Same(minimal, await store.ReadAsync(minimal.Id));
        var profile = new FermentationProfile { Name = "Simple", Steps = [steps[0] with { Id = Guid.NewGuid() }] };
        var added = await store.EditProfileAsync(minimal.Id, minimal.ConcurrencyToken, profile);
        Same(minimal with { Profile = profile, ConcurrencyToken = added }, await store.ReadAsync(minimal.Id));
        await store.EditProfileAsync(minimal.Id, added, null);

        var keg = Minimal() with { RevisionNumber = 3, Packaging = new() { Method = PackagingMethod.Keg } };
        await store.AddDraftAsync(keg);
        Same(keg, await store.ReadAsync(keg.Id));
        await Assert.ThrowsAsync<ArgumentException>(() => store.AddDraftAsync(Minimal() with { RevisionNumber = 5 }));

        // Exercise the composite FK independently of domain validation.
        var error = await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() =>
            db.Set<PackagingPlan>().Where(p => EF.Property<Guid>(p, "RecipeVersionId") == keg.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.PrimingIngredientId, v.Ingredients[0].Id)));
        Assert.True(error is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation }
            or Microsoft.Data.Sqlite.SqliteException { SqliteExtendedErrorCode: 787 });
        Same(keg, await store.ReadAsync(keg.Id));


        db.Remove(await db.Set<HopDetail>().SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
}
