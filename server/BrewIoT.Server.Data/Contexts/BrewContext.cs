using Microsoft.EntityFrameworkCore;
using BrewIoT.Server.Data.Models;

namespace BrewIoT.Server.Data.Contexts;

public partial class BrewContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<Models.Device> Devices => Set<Models.Device>();
    
    public DbSet<DeviceReading> DeviceReadings => Set<DeviceReading>();
    
    public DbSet<Job> Jobs => Set<Job>();
    
    public DbSet<JobStage> JobStages => Set<JobStage>();
    
    public DbSet<Recipe> Recipes => Set<Recipe>();
    
    public DbSet<RecipeStep> RecipeSteps => Set<RecipeStep>();
}
