using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Recipes;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.Data.Recipes;

public sealed partial class RecipeStore
{
    async Task<BeerRecipe> LockRoot(BrewContext db, Guid versionId, CancellationToken ct)
    {
        var roots = db.Set<BeerRecipe>().Where(r => db.Set<RecipeVersion>()
            .Any(v => v.Id == versionId && v.RecipeId == r.Id));
        var now = clock.GetUtcNow();
        if (await roots.Where(r => r.ArchivedUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.UpdatedUtc, now), ct) == 0)
        {
            if (!await roots.AnyAsync(ct)) throw new KeyNotFoundException();
            throw new DbUpdateConcurrencyException("Recipe archived.");
        }
        return await roots.SingleAsync(ct);
    }

    public async Task ArchiveAsync(Guid versionId, Guid token, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var root = await LockRoot(db, versionId, ct);
        var latest = await db.Set<RecipeVersion>().Where(v => v.RecipeId == root.Id)
            .OrderByDescending(v => v.RevisionNumber).FirstAsync(ct);
        if (latest.Id != versionId || latest.ConcurrencyToken != token)
            throw new DbUpdateConcurrencyException("Refresh the latest version before archiving.");
        db.Entry(root).Property(r => r.ArchivedUtc).CurrentValue = clock.GetUtcNow();
        await db.SaveRecipeAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<RecipeVersion> CopyAsync(Guid versionId, Guid token, string name, bool duplicate, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var root = await LockRoot(db, versionId, ct);
        var source = await Versions(db).AsNoTracking().SingleAsync(v => v.Id == versionId, ct);
        if (source.ConcurrencyToken != token)
            throw new DbUpdateConcurrencyException("Version changed.");
        var now = clock.GetUtcNow();
        if (duplicate)
        {
            root = new BeerRecipe { Name = name, Description = source.Description, CreatedUtc = now, UpdatedUtc = now };
            db.Add(root);
        }
        else
        {
            if (source.Status != RevisionStatus.Published || await db.Set<RecipeVersion>()
                .AnyAsync(v => v.RecipeId == source.RecipeId && v.RevisionNumber > source.RevisionNumber, ct))
                throw new DbUpdateConcurrencyException("Only the latest published revision can start a new draft.");
            db.Entry(root).Property(r => r.Name).CurrentValue = name;
        }

        var draft = Clone(source, root.Id, duplicate ? 1 : checked(source.RevisionNumber + 1), name, now);
        RecipeRules.Validate(draft);
        db.Add(draft);
        await db.SaveRecipeAsync(ct);
        await tx.CommitAsync(ct);
        return draft;
    }

    static RecipeVersion Clone(RecipeVersion source, Guid recipeId, int revision, string name, DateTimeOffset now)
    {
        var manual = source.ProcessSteps.ToDictionary(s => s.Id, _ => Guid.NewGuid());
        var steps = (source.Profile?.Steps ?? []).ToDictionary(s => s.Id, _ => Guid.NewGuid());
        var ingredients = source.Ingredients.ToDictionary(i => i.Id, _ => Guid.NewGuid());
        return source with
        {
            Id = Guid.NewGuid(), RecipeId = recipeId, RevisionNumber = revision, Name = name,
            CreatedUtc = now, PublishedUtc = null, Status = RevisionStatus.Draft, ConcurrencyToken = Guid.NewGuid(),
            ProcessSteps = source.ProcessSteps.Select(s => s with { Id = manual[s.Id] }).ToList(),
            Profile = source.Profile is { } profile ? profile with
            {
                Id = Guid.NewGuid(), Steps = profile.Steps.Select(s => s with { Id = steps[s.Id] }).ToList()
            } : null,
            Ingredients = source.Ingredients.Select(i => i with
            {
                Id = ingredients[i.Id],
                ProcessStepId = i.ProcessStepId is Guid process ? manual[process] : null,
                FermentationStepId = i.FermentationStepId is Guid step ? steps[step] : null
            }).ToList(),
            Packaging = source.Packaging is { PrimingIngredientId: Guid priming } plan
                ? plan with { PrimingIngredientId = ingredients[priming] } : source.Packaging
        };
    }
}
