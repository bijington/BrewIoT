using BrewIoT.Server.Data.Contexts;
using BrewIoT.Shared.Models;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.ApiService;

// Keep the old device check isolated from v1. This records an association only,
// without claiming a lease, creating stages or dispatching a command.
internal static class LegacyJobRecorder
{
    public static async Task<Job?> TryRecordAsync(BrewContext context, int deviceId, int recipeId,
        CancellationToken cancellationToken)
    {
        if (!await context.Devices.AnyAsync(d => d.Id == deviceId, cancellationToken) ||
            !await context.Recipes.AnyAsync(r => r.Id == recipeId, cancellationToken) ||
            await context.Jobs.AnyAsync(j => j.DeviceId == deviceId, cancellationToken))
            return null;

        var row = new Data.Models.Job { DeviceId = deviceId, RecipeId = recipeId };
        context.Jobs.Add(row);
        await context.SaveChangesAsync(cancellationToken);
        return new Job { Id = row.Id, DeviceId = row.DeviceId, RecipeId = row.RecipeId };
    }
}
