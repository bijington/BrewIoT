using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Data.Recipes;
using BrewIoT.Server.Recipes;
using BrewIoT.Shared.Models.V1;
using Microsoft.EntityFrameworkCore;
using static BrewIoT.Server.ApiService.V1.RecipeMapper;

namespace BrewIoT.Server.ApiService.V1;

internal static partial class OperatorApi
{
    public static void MapOperatorApi(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization().AddEndpointFilter(Errors);
        var write = api.MapGroup("").RequireAuthorization(policy => policy.RequireRole("Operator"));

        api.MapGet("/session", (HttpContext context) => new SessionDto(context.User.IsInRole("Operator")));
        api.MapGet("/recipes", ListRecipes);
        api.MapGet("/recipes/{recipeId:guid}/versions", ListRecipes);
        api.MapGet("/versions/{id:guid}", async (Guid id, RecipeStore store, CancellationToken ct) =>
            ToDto(await store.ReadAsync(id, ct)));
        write.MapPost("/recipes", Create);
        write.MapPut("/versions/{id:guid}/metadata", async (Guid id, MetadataEdit edit, RecipeStore store, CancellationToken ct) =>
            new RevisionRequest(await store.EditMetadataAsync(id, edit.ConcurrencyToken, edit.Name, edit.Description, edit.Notes, ct)));
        write.MapPut("/versions/{id:guid}/draft", async (Guid id, DraftEdit edit, RecipeStore store, CancellationToken ct) =>
            new RevisionRequest(await store.SaveDraftAsync(id, edit.ConcurrencyToken, edit.Name, edit.Description,
                edit.Notes, ToDomain(edit.Profile), ct)));
        write.MapPost("/devices/{id:guid}/check-profile", async (Guid id, FermentationProfileDto profile,
            Data.Runs.RunStore store, CancellationToken ct) =>
        {
            await store.CheckProfileAsync(id, ToDomain(profile), ct);
            return Results.NoContent();
        });
        write.MapPut("/versions/{id:guid}/profile", async (Guid id, ProfileEdit edit, RecipeStore store, CancellationToken ct) =>
            new RevisionRequest(await store.EditProfileAsync(id, edit.ConcurrencyToken,
                edit.Profile is null ? null : ToDomain(edit.Profile), ct)));
        write.MapPost("/versions/{id:guid}/publish", async (Guid id, RevisionRequest input, RecipeStore store, CancellationToken ct) =>
            new RevisionRequest(await store.PublishAsync(id, input.ConcurrencyToken, ct)));
        write.MapPost("/versions/{id:guid}/duplicate", async (Guid id, CopyRequest input, RecipeStore store, CancellationToken ct) =>
            Created(await store.CopyAsync(id, input.ConcurrencyToken, input.Name, true, ct)));
        write.MapPost("/versions/{id:guid}/draft", async (Guid id, CopyRequest input, RecipeStore store, CancellationToken ct) =>
            Created(await store.CopyAsync(id, input.ConcurrencyToken, input.Name, false, ct)));
        write.MapPost("/versions/{id:guid}/archive", async (Guid id, RevisionRequest input, RecipeStore store, CancellationToken ct) =>
        {
            await store.ArchiveAsync(id, input.ConcurrencyToken, ct);
            return Results.NoContent();
        });
        MapResources(api, write);
        MapMonitoring(api);
    }

    static async ValueTask<object?> Errors(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try { return await next(context); }
        catch (KeyNotFoundException) { return Results.Problem(statusCode: 404, title: "Resource not found."); }
        catch (DbUpdateConcurrencyException) { return Conflict("Stale or locked resource. Reload before editing."); }
        catch (DbUpdateException) { return Conflict("The change conflicts with a saved identifier or reference."); }
        catch (Data.Runs.ControllerUnavailableException) { return Conflict("Controller unavailable or leased."); }
        catch (Data.Runs.BatchUnavailableException) { return Conflict("Batch unavailable or leased."); }
        catch (ArgumentException error)
        {
            return Results.Problem(statusCode: 422, title: "Invalid request.", detail: error.Message);
        }
    }

    static IResult Conflict(string title) => Results.Problem(statusCode: 409, title: title);

    static IQueryable<T> Page<T>(this IQueryable<T> query, int? offset, int? limit)
    {
        if (offset is < 0 || limit is < 1 or > 100) throw new ArgumentException("Use offset >= 0 and limit 1–100.");
        return query.Skip(offset ?? 0).Take(limit ?? 25);
    }

    static async Task<VersionSummary[]> ListRecipes(BrewContext db, Guid? recipeId, int? offset,
        int? limit, bool? includeArchived, bool? allVersions, string? search, CancellationToken ct)
    {
        if (search?.Length > 200) throw new ArgumentException("Search is limited to 200 characters.");
        var term = search?.Trim() ?? "";
        var versions = db.Set<RecipeVersion>();
        var query = from v in versions
                    join r in db.Set<BeerRecipe>() on v.RecipeId equals r.Id
                    where (includeArchived == true || r.ArchivedUtc == null) &&
                        (recipeId.HasValue ? v.RecipeId == recipeId : allVersions == true ||
                            !versions.Any(other => other.RecipeId == v.RecipeId && other.RevisionNumber > v.RevisionNumber))
                    orderby v.CreatedUtc descending, v.RevisionNumber descending, v.Id
                    select new { v.Id, v.RecipeId, v.RevisionNumber, v.Status, v.Name, v.ConcurrencyToken, r.ArchivedUtc };
        // Stream only summaries for filtered searches. SQLite lower() folds ASCII only.
        var page = query.Page(offset, limit);
        var rows = term.Length == 0 ? await page.ToListAsync(ct) :
            await query.AsAsyncEnumerable().Where(v => v.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                .Skip(offset ?? 0).Take(limit ?? 25).ToListAsync(ct);
        return rows.Select(v => new VersionSummary(v.Id, v.RecipeId, v.RevisionNumber, Code(v.Status), v.Name,
            v.ConcurrencyToken, v.ArchivedUtc)).ToArray();
    }

    static async Task<IResult> Create(RecipeContent input, RecipeStore store, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var recipe = new BeerRecipe { Name = input.Name, Description = input.Description, CreatedUtc = now, UpdatedUtc = now };
        var draft = ToDomain(input, recipe.Id, now);
        await store.AddDraftAsync(draft, recipe, ct);
        return Created(draft);
    }

    static IResult Created(RecipeVersion draft) => Results.Created($"/api/v1/versions/{draft.Id}", ToDto(draft));
}
