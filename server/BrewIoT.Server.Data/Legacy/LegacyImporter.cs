using System.Data;
using System.Text.Json;
using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Data.Runs;
using BrewIoT.Server.Recipes;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.Data.Legacy;

public sealed record ImportReport(int Imported, int Unchanged, List<string> Review,
    int PreservedJobs, int PreservedJobStages, int PreservedReadings);

public static class LegacyImporter
{
    // Run offline on one database. Never reconstruct runs or telemetry from incomplete evidence.
    public static async Task<ImportReport> ImportAsync(BrewContext db, TimeProvider clock, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await db.Set<ActiveDeviceJob>().AnyAsync(ct))
            throw new InvalidOperationException("Resolve all active and uncertain jobs before import.");

        var previous = await db.Set<LegacyMapping>().AsNoTracking().ToDictionaryAsync(m => (m.SourceTable, m.SourceId), ct);
        var review = new List<string>();
        int imported = 0, unchanged = 0;
        var now = clock.GetUtcNow();

        bool IsNew(string table, int id, string json)
        {
            if (!previous.Remove((table, id), out var entry)) return true;
            if (entry.SourceJson == json) unchanged++;
            else review.Add($"{table}/{id}: source changed since import");
            return false;
        }

        foreach (var device in await db.Devices.AsNoTracking().OrderBy(d => d.Id).ToListAsync(ct))
        {
            var json = JsonSerializer.Serialize(new { device.Name, device.DeviceType });
            if (!IsNew("Devices", device.Id, json)) continue;
            if (!Enum.IsDefined(device.DeviceType) || string.IsNullOrWhiteSpace(device.Name) || device.Name.Trim().Length > 200)
            {
                review.Add($"Devices/{device.Id}: invalid name or platform");
                continue;
            }
            // No verified firmware, capabilities or installed policy. Protocol 0 prevents starts.
            var controller = new Controller(Guid.NewGuid(), device.Name.Trim(), device.DeviceType.ToString(), "{}", "unknown", 0);
            db.Add(controller);
            db.Add(new DevicePolicy(Guid.NewGuid(), controller.Id, 1, LossMode.Pause, 30, null, now, null, Guid.NewGuid()));
            db.Add(new LegacyMapping("Devices", device.Id, controller.Id, json));
            imported++;
        }

        var recipes = await db.Recipes.AsNoTracking().Include(r => r.Steps.OrderBy(s => s.Id)).OrderBy(r => r.Id).ToListAsync(ct);
        foreach (var row in recipes)
        {
            var json = JsonSerializer.Serialize(new { row.Name, row.Version, row.Steps });
            if (!IsNew("Recipes", row.Id, json)) continue;
            var name = row.Name.Trim();
            var notes = $"Legacy Recipes/{row.Id}, version {row.Version}.";
            if (row.Steps.Count != 0)
                notes += "\nUnordered steps for manual review (no temperature or duration):\n" +
                    string.Join("\n", row.Steps.Select(s => $"#{s.Id} {s.Name}"));
            if (name.Length is 0 or > 200 || notes.Length > 8000)
            {
                review.Add($"Recipes/{row.Id}: name or step notes outside allowed length");
                continue;
            }
            var recipe = new BeerRecipe { Name = name, CreatedUtc = now, UpdatedUtc = now };
            var draft = new RecipeVersion { RecipeId = recipe.Id, RevisionNumber = 1, Name = name, Notes = notes, CreatedUtc = now };
            RecipeRules.Validate(recipe);
            RecipeRules.Validate(draft);
            db.Add(recipe);
            db.Add(draft);
            db.Add(new LegacyMapping("Recipes", row.Id, recipe.Id, json));
            imported++;
        }

        var linked = recipes.SelectMany(r => r.Steps).Select(s => s.Id).ToHashSet();
        foreach (var id in await db.RecipeSteps.Select(s => s.Id).OrderBy(id => id).ToListAsync(ct))
            if (!linked.Contains(id)) review.Add($"RecipeSteps/{id}: missing parent");
        foreach (var (table, id) in previous.Keys)
            review.Add($"{table}/{id}: source no longer present");

        var result = new ImportReport(imported, unchanged, review, await db.Jobs.CountAsync(ct),
            await db.JobStages.CountAsync(ct), await db.DeviceReadings.CountAsync(ct));
        await db.SaveRecipeAsync(ct);
        await transaction.CommitAsync(ct);
        return result;
    }
}
