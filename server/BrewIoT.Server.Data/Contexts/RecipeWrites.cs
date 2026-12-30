using BrewIoT.Server.Recipes;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.Data.Contexts;

public partial class BrewContext
{
    // RecipeStore owns a fresh unit of work and checks draft status before changing children.
    internal Task<int> SaveRecipeAsync(CancellationToken ct) => base.SaveChangesAsync(true, ct);

    internal Task<int> SaveRunAsync(CancellationToken ct)
    {
        foreach (var entry in ChangeTracker.Entries().Where(e =>
            e.Metadata.ClrType.Namespace == typeof(Runs.ControllerJob).Namespace &&
            e.State is EntityState.Added or EntityState.Modified))
        {
            foreach (var property in entry.Properties)
            {
                var value = property.CurrentValue;
                if ((value == null && !property.Metadata.IsNullable) ||
                    (value is Guid id && id == Guid.Empty) ||
                    (value is DateTimeOffset instant && instant.Offset != TimeSpan.Zero) ||
                    (value is Enum code && !Enum.IsDefined(code.GetType(), code)) ||
                    (value is string text && (string.IsNullOrWhiteSpace(text) || text.Length > property.Metadata.GetMaxLength())))
                    throw new ArgumentException($"Invalid {entry.Metadata.ClrType.Name}.{property.Metadata.Name}.");
            }
        }
        return base.SaveChangesAsync(true, ct);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RejectDirectWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        RejectDirectWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    void RejectDirectWrites()
    {
        if (ChangeTracker.Entries().Any(e => (e.Metadata.ClrType.Namespace == typeof(BeerRecipe).Namespace || e.Metadata.ClrType.Namespace == typeof(Runs.ControllerJob).Namespace)
            && e.State is EntityState.Added or EntityState.Deleted or EntityState.Modified))
            throw new InvalidOperationException("Use RecipeStore or RunStore for aggregate changes.");
    }
}
