using BrewIoT.Server.Recipes;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.Data.Contexts;

public partial class BrewContext
{
    // RecipeStore owns a fresh unit of work and checks draft status before changing children.
    internal Task<int> SaveRecipeAsync(CancellationToken ct) => base.SaveChangesAsync(true, ct);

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
        if (ChangeTracker.Entries().Any(e => e.Metadata.ClrType.Namespace == typeof(BeerRecipe).Namespace
            && e.State is EntityState.Added or EntityState.Deleted or EntityState.Modified))
            throw new InvalidOperationException("Use RecipeStore for recipe changes.");
    }
}
