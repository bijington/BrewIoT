using System.Linq.Expressions;
using BrewIoT.Shared.Models;
using Entity = BrewIoT.Server.Data.Models;

namespace BrewIoT.Server.ApiService;

using Device = BrewIoT.Shared.Models.Device;

// Project only the columns exposed by the existing clients, before materialising the query.
internal static class LegacyProjections
{
    public static readonly Expression<Func<Entity.Device, Device>> Device = row => new Device
    {
        Id = row.Id,
        Name = row.Name,
        DeviceType = (DeviceType)row.DeviceType
    };

    public static readonly Expression<Func<Entity.DeviceReading, DeviceReading>> Reading = row => new DeviceReading
    {
        Id = row.Id,
        DeviceId = row.DeviceId,
        Timestamp = row.Timestamp,
        LiquidTemperature = row.LiquidTemperature,
        AmbientTemperature = row.AmbientTemperature,
        TargetTemperature = row.TargetTemperature
    };

    public static readonly Expression<Func<Entity.Recipe, Recipe>> Recipe = row => new Recipe
    {
        Id = row.Id,
        Name = row.Name,
        Version = row.Version
    };

    public static readonly Expression<Func<Entity.Job, Job>> Job = row => new Job
    {
        Id = row.Id,
        DeviceId = row.DeviceId,
        RecipeId = row.RecipeId
    };

    public static readonly Expression<Func<Entity.JobStage, JobStage>> Stage = row => new JobStage
    {
        Id = row.Id,
        JobId = row.JobId,
        RecipeStepId = row.RecipeStepId,
        RecipeStep = new RecipeStep { Id = row.RecipeStepId, Name = row.RecipeStep.Name },
        StartTime = row.StartTime,
        EndTime = row.EndTime,
        Status = (JobStageStatus)row.Status
    };
}
