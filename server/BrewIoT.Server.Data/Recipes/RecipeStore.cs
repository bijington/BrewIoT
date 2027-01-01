using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Recipes;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.Data.Recipes;

public sealed partial class RecipeStore(IDbContextFactory<BrewContext> factory, TimeProvider clock)
{
    static IQueryable<RecipeVersion> Versions(BrewContext db) =>
        db.Set<RecipeVersion>().AsSplitQuery()
            .Include(v => v.ProcessSteps.OrderBy(s => s.Order))
            .Include(v => v.Profile).ThenInclude(p => p!.Steps.OrderBy(s => s.Order))
            .Include(v => v.TargetWater)
            .Include(v => v.Packaging)
            .Include(v => v.Ingredients.OrderBy(i => i.Order)).ThenInclude(i => i.Fermentable)
            .Include(v => v.Ingredients).ThenInclude(i => i.Hop)
            .Include(v => v.Ingredients).ThenInclude(i => i.Yeast)
            .Include(v => v.Ingredients).ThenInclude(i => i.Water)
            .Include(v => v.Ingredients).ThenInclude(i => i.Other);

    public async Task<RecipeVersion> ReadAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var version = await Versions(db).SingleOrDefaultAsync(v => v.Id == id, ct) ?? throw new KeyNotFoundException();
        await transaction.CommitAsync(ct);
        return version;
    }

    public async Task AddDraftAsync(RecipeVersion draft, BeerRecipe? newRecipe = null, CancellationToken ct = default)
    {
        RecipeRules.Validate(draft);
        if (draft.Status != RevisionStatus.Draft)
            throw new ArgumentException("Only drafts can be inserted.", nameof(draft));

        await using var db = await factory.CreateDbContextAsync(ct);
        if (newRecipe != null)
        {
            RecipeRules.Validate(newRecipe);
            if (newRecipe.Id != draft.RecipeId)
                throw new ArgumentException("Recipe ID mismatch.", nameof(newRecipe));
            db.Add(newRecipe);
        }

        var latest = await db.Set<RecipeVersion>().Where(v => v.RecipeId == draft.RecipeId)
            .MaxAsync(v => (int?)v.RevisionNumber, ct) ?? 0;
        if (draft.RevisionNumber != latest + 1)
            throw new ArgumentException("Expected the next revision.", nameof(draft));

        db.Add(draft);
        await db.SaveRecipeAsync(ct);
    }

    public Task<Guid> PublishAsync(Guid id, Guid token, CancellationToken ct = default) =>
        ChangeDraftAsync(id, token, true, null, null, ct);

    public Task<Guid> EditProfileAsync(Guid id, Guid token, FermentationProfile? profile, CancellationToken ct = default) =>
        ChangeDraftAsync(id, token, false, profile, null, ct);

    public Task<Guid> EditMetadataAsync(Guid id, Guid token, string name, string? description, string? notes, CancellationToken ct) =>
        ChangeDraftAsync(id, token, false, null, draft => draft with { Name = name, Description = description, Notes = notes }, ct);

    public Task<Guid> SaveDraftAsync(Guid id, Guid token, string name, string? description, string? notes,
        FermentationProfile profile, CancellationToken ct) =>
        ChangeDraftAsync(id, token, false, profile, draft => draft with
        {
            Name = name, Description = description, Notes = notes, Profile = profile
        }, ct);

    async Task<Guid> ChangeDraftAsync(Guid id, Guid token, bool publish, FermentationProfile? profile,
        Func<RecipeVersion, RecipeVersion>? edit, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var root = await LockRoot(db, id, ct);
        var next = Guid.NewGuid();
        var changed = await db.Set<RecipeVersion>()
            .Where(v => v.Id == id && v.Status == RevisionStatus.Draft && v.ConcurrencyToken == token)
            .ExecuteUpdateAsync(set => set.SetProperty(v => v.ConcurrencyToken, next), ct);
        if (changed != 1)
            throw new DbUpdateConcurrencyException("Draft missing, published or changed.");

        if (!publish && (edit == null || profile != null))
        {
            // Park old positions outside both ranges so swaps never violate the unique index.
            var steps = db.Set<FermentationStep>().Where(s => EF.Property<Guid>(s, "RecipeVersionId") == id);
            var offset = Math.Max(await steps.CountAsync(ct), profile?.Steps.Count ?? 0);
            await steps.ExecuteUpdateAsync(set => set.SetProperty(s => s.Order, s => s.Order + offset), ct);
        }

        var draft = await Versions(db).SingleAsync(v => v.Id == id, ct);
        if (edit != null)
        {
            var updated = edit(draft);
            RecipeRules.Validate(updated);
            db.Entry(draft).CurrentValues.SetValues(updated);
            if (profile != null) ReplaceProfile(db, draft, profile);
            db.Entry(root).CurrentValues.SetValues(root with { Name = updated.Name, Description = updated.Description });
        }
        else if (publish)
        {
            var published = draft with { Status = RevisionStatus.Published, PublishedUtc = clock.GetUtcNow() };
            RecipeRules.Validate(published);
            db.Entry(draft).CurrentValues.SetValues(published);
        }
        else
        {
            RecipeRules.Validate(draft with { Profile = profile });
            ReplaceProfile(db, draft, profile);
        }

        await db.SaveRecipeAsync(ct);
        await transaction.CommitAsync(ct);
        return next;
    }

    static void ReplaceProfile(BrewContext db, RecipeVersion draft, FermentationProfile? replacement)
    {
        if (draft.Profile is not { } current)
        {
            db.Entry(draft).Reference(v => v.Profile).CurrentValue = replacement;
            return;
        }

        if (replacement == null)
        {
            db.RemoveRange(current.Steps);
            db.Remove(current);
            return;
        }

        if (current.Id != replacement.Id)
            throw new ArgumentException("Keep the draft profile ID.", nameof(replacement));

        db.Entry(current).CurrentValues.SetValues(replacement);
        var remaining = replacement.Steps.ToDictionary(s => s.Id);
        foreach (var step in current.Steps.ToArray())
        {
            if (remaining.Remove(step.Id, out var updated))
                db.Entry(step).CurrentValues.SetValues(updated);
            else
                db.Remove(step);
        }
        current.Steps.AddRange(remaining.Values);
    }
}
