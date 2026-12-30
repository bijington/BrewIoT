using BrewIoT.Server.Recipes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BrewIoT.Server.Data.Contexts;

public sealed class PostgresBrewContext(DbContextOptions<PostgresBrewContext> options) : BrewContext(options);

public sealed class PostgresFactory : IDesignTimeDbContextFactory<PostgresBrewContext>
{
    public PostgresBrewContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PostgresBrewContext>().UseNpgsql().Options);
}

public sealed class SqliteFactory : IDesignTimeDbContextFactory<BrewContext>
{
    public BrewContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<BrewContext>().UseSqlite().Options);
}

public partial class BrewContext
{
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<BeerRecipe>().ToTable("BeerRecipes");
        var version = model.Entity<RecipeVersion>();
        version.ToTable("RecipeVersions", table =>
        {
            table.HasCheckConstraint("CK_Revision", "\"RevisionNumber\" > 0");
            table.HasCheckConstraint("CK_Publication",
                "(\"Status\" = 'Draft' AND \"PublishedUtc\" IS NULL) OR (\"Status\" = 'Published' AND \"PublishedUtc\" IS NOT NULL)");
        });
        version.HasOne<BeerRecipe>().WithMany().HasForeignKey(v => v.RecipeId).OnDelete(DeleteBehavior.Restrict);
        version.HasIndex(v => new { v.RecipeId, v.RevisionNumber }).IsUnique();
        version.Property(v => v.ConcurrencyToken).IsConcurrencyToken();

        version.HasMany(v => v.Ingredients).WithOne().HasForeignKey("RecipeVersionId").IsRequired().OnDelete(DeleteBehavior.Restrict);
        version.HasMany(v => v.ProcessSteps).WithOne().HasForeignKey("RecipeVersionId").IsRequired().OnDelete(DeleteBehavior.Restrict);
        version.HasOne(v => v.Profile).WithOne().HasForeignKey<FermentationProfile>("RecipeVersionId")
            .IsRequired().OnDelete(DeleteBehavior.Restrict);
        version.HasOne(v => v.Packaging).WithOne().HasForeignKey<PackagingPlan>("RecipeVersionId")
            .OnDelete(DeleteBehavior.Restrict);
        version.HasOne(v => v.TargetWater).WithOne().HasForeignKey<TargetWaterProfile>("RecipeVersionId")
            .OnDelete(DeleteBehavior.Restrict);
        model.Entity<PackagingPlan>().HasKey("RecipeVersionId");
        model.Entity<TargetWaterProfile>().HasKey("RecipeVersionId");

        // Include the revision in alternate keys so links cannot cross revisions.
        model.Entity<FermentationProfile>().HasMany(p => p.Steps).WithOne()
            .HasForeignKey("RecipeVersionId", "ProfileId").HasPrincipalKey("RecipeVersionId", "Id").IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
        model.Entity<FermentationStep>().HasIndex("ProfileId", "Order").IsUnique();
        model.Entity<RecipeProcessStep>().HasIndex("RecipeVersionId", "Order").IsUnique();
        var ingredient = model.Entity<RecipeIngredient>();
        ingredient.ToTable("RecipeIngredient", table =>
        {
            table.HasCheckConstraint("CK_IngredientOrder", "\"Order\" > 0");
            table.HasCheckConstraint("CK_IngredientLink", "\"ProcessStepId\" IS NULL OR \"FermentationStepId\" IS NULL");
        });
        model.Entity<RecipeProcessStep>().ToTable("RecipeProcessStep", table =>
            table.HasCheckConstraint("CK_ProcessOrder", "\"Order\" > 0"));
        model.Entity<FermentationStep>().ToTable("FermentationStep", table =>
            table.HasCheckConstraint("CK_Step", "\"Order\" > 0 AND \"DurationSeconds\" > 0 AND \"ToleranceC\" > 0"));
        ingredient.HasIndex("RecipeVersionId", "Order").IsUnique();
        ingredient.HasOne<RecipeProcessStep>().WithMany().HasForeignKey("RecipeVersionId", "ProcessStepId")
            .HasPrincipalKey("RecipeVersionId", "Id").OnDelete(DeleteBehavior.Restrict);
        ingredient.HasOne<FermentationStep>().WithMany().HasForeignKey("RecipeVersionId", "FermentationStepId")
            .HasPrincipalKey("RecipeVersionId", "Id").OnDelete(DeleteBehavior.Restrict);
        model.Entity<PackagingPlan>().HasOne<RecipeIngredient>().WithMany()
            .HasForeignKey("RecipeVersionId", "PrimingIngredientId").HasPrincipalKey("RecipeVersionId", "Id")
            .OnDelete(DeleteBehavior.Restrict);

        ingredient.HasOne(i => i.Fermentable).WithOne().HasForeignKey<FermentableDetail>("IngredientId").OnDelete(DeleteBehavior.Restrict);
        model.Entity<FermentableDetail>().HasKey("IngredientId");
        ingredient.HasOne(i => i.Hop).WithOne().HasForeignKey<HopDetail>("IngredientId").OnDelete(DeleteBehavior.Restrict);
        model.Entity<HopDetail>().HasKey("IngredientId");
        ingredient.HasOne(i => i.Yeast).WithOne().HasForeignKey<YeastDetail>("IngredientId").OnDelete(DeleteBehavior.Restrict);
        model.Entity<YeastDetail>().HasKey("IngredientId");
        ingredient.HasOne(i => i.Water).WithOne().HasForeignKey<WaterDetail>("IngredientId").OnDelete(DeleteBehavior.Restrict);
        model.Entity<WaterDetail>().HasKey("IngredientId");
        ingredient.HasOne(i => i.Other).WithOne().HasForeignKey<OtherIngredientDetail>("IngredientId").OnDelete(DeleteBehavior.Restrict);
        model.Entity<OtherIngredientDetail>().HasKey("IngredientId");

        ConfigureRuns(model);
        var mapping = model.Entity<Legacy.LegacyMapping>();
        mapping.HasKey(m => new { m.SourceTable, m.SourceId });
        mapping.Property(m => m.SourceTable).HasMaxLength(32);
        mapping.HasIndex(m => m.TargetId).IsUnique();
        foreach (var entity in model.Model.GetEntityTypes().Where(e =>
            e.ClrType.Namespace == typeof(BeerRecipe).Namespace || e.ClrType.Namespace == typeof(Runs.ControllerJob).Namespace))
        {
            foreach (var property in entity.GetProperties())
            {
                var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                var name = property.Name;
                if (type == typeof(Guid))
                    property.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
                if (type == typeof(string))
                    property.SetMaxLength(name.EndsWith("Json", StringComparison.Ordinal) ? 32768 :
                        name is "Notes" or "Instructions" or "Description" ? 8000 : 200);
                if (type.IsEnum)
                {
                    property.SetProviderClrType(typeof(string));
                    property.SetMaxLength(32);
                }
                if (type == typeof(DateTimeOffset))
                    property.SetValueConverter(new ValueConverter<DateTimeOffset, long>(
                        value => value.UtcTicks, ticks => new DateTimeOffset(ticks, TimeSpan.Zero)));
                if (type == typeof(decimal))
                    property.SetValueConverter(NumberConverter(name));
            }
        }
    }

    static long Fixed(decimal value, decimal scale)
    {
        var encoded = checked((long)(value * scale));
        return encoded / scale == value ? encoded : throw new ArgumentOutOfRangeException(nameof(value));
    }

    static ValueConverter NumberConverter(string name)
    {
        if (name is "HeatingOutput" or "CoolingOutput")
            return new ValueConverter<decimal, int>(v => checked((int)Fixed(v, 10000m)), v => v / 10000m);
        if (name == "Value")
            return new ValueConverter<decimal, long>(v => Fixed(v, 1000000m), v => v / 1000000m);
        var scale = RecipeRules.Scale(name);
        if (RecipeRules.UsesInt32(name))
            return new ValueConverter<decimal, int>(v => checked((int)RecipeRules.Encode(name, v)), v => v / scale);

        return new ValueConverter<decimal, long>(v => RecipeRules.Encode(name, v), v => v / scale);
    }
}
