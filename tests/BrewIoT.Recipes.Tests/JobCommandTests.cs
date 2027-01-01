using BrewIoT.Device.Contracts.V1;
using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Data.Recipes;
using BrewIoT.Server.Data.Runs;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BrewIoT.Recipes.Tests;

public partial class RecipeTests
{
    [Fact]
    public Task SqliteJobControls() => WithSqlite(ExerciseJobControls);

    [PostgresFact]
    public Task PostgresJobControls() => WithPostgres(ExerciseJobControls);

    async Task ExerciseJobControls(BrewContextFactory factory)
    {
        await using var db = factory.CreateDbContext();
        await db.Database.MigrateAsync();
        db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        var clock = new DispatchClock();
        var device = Guid.NewGuid();
        var boot = Guid.NewGuid();
        var connection = Guid.NewGuid();
        var recipes = new RecipeStore(factory, clock);
        var version = Complete();
        await recipes.AddDraftAsync(version, recipe);
        await recipes.PublishAsync(version.Id, version.ConcurrencyToken);
        var runs = new RunStore(factory, clock);
        await runs.RegisterAsync(new Controller(device, "Test", "Sim", "{}", "1", 1));
        await runs.AcknowledgePolicyAsync(device, 1);
        var batch = new BrewBatch(Guid.NewGuid(), version.Id, "Test", clock.Time);
        await runs.CreateBatchAsync(batch);

        var store = new DispatchStore(factory, clock, TimeSpan.FromSeconds(30));
        var sent = new List<IDeviceCommand>();
        Task Receive(IDeviceMessage report) => store.ReceiveAsync(connection, report, false, (cmd, _, _) =>
        {
            if (cmd.Type != "requestState") sent.Add(cmd);
            return Task.CompletedTask;
        }, default);
        long sequence = 0;
        Task State(string status = "idle", Guid? job = null, Guid? stage = null, int revision = 1)
        {
            clock.Time = clock.Time.AddSeconds(1);
            return Receive(new DeviceState(1, device, boot, Guid.NewGuid(), ++sequence, clock.Time,
                status, revision, job, stage, 0, 0));
        }
        Task<ControllerJob> Start() => store.StartAsync(device, batch.Id, connection, default);
        await Assert.ThrowsAsync<ControllerUnavailableException>(Start);
        await Receive(new DeviceHeartbeat(1, device, boot, Guid.NewGuid(), 1, Guid.NewGuid(), clock.Time));
        var caps = new Capabilities(1, device, "Test", "1", 1, true, false, -5, 40);
        await Receive(caps);
        await State();
        await Assert.ThrowsAsync<ArgumentException>(() => runs.CheckProfileAsync(device, version.Profile!, default));
        await Assert.ThrowsAsync<ArgumentException>(Start);
        await Receive(caps with { CanCool = true });
        await runs.CheckProfileAsync(device, version.Profile!, default);
        Assert.Empty(await db.Set<OutboxCommand>().ToListAsync());
        await State(revision: 2);
        await Assert.ThrowsAsync<ControllerUnavailableException>(Start);
        await State();
        await store.StartAsync(device, batch.Id, connection, default, 1, preflight: true);
        Assert.Empty(await db.Set<ControllerJob>().ToListAsync());
        Assert.Empty(await db.Set<ActiveDeviceJob>().ToListAsync());
        Assert.Empty(await db.Set<OutboxCommand>().ToListAsync());
        await Assert.ThrowsAsync<ControllerUnavailableException>(() =>
            store.StartAsync(device, batch.Id, connection, default, 2));
        var before = await Start();
        await store.ControlAsync(device, before.Id, "cancelJob", connection, default);
        Assert.Empty(await db.Set<ActiveDeviceJob>().ToListAsync());
        Assert.Empty(sent);
        var job = await Start();
        await Assert.ThrowsAsync<ControllerUnavailableException>(Start);
        await State();
        var start = Assert.IsType<StartJobCommand>(Assert.Single(sent));
        var stage = start.Steps[0].StageId;
        await State("running", job.Id, stage);
        Task Control(string type) => store.ControlAsync(device, job.Id, type, connection, default);
        await Assert.ThrowsAsync<ControllerUnavailableException>(() => Control("resumeJob"));
        await Control("pauseJob");
        await State("running", job.Id, stage);
        Assert.Equal("pauseJob", sent.Last().Type);
        await State("paused", job.Id, stage);
        await Control("resumeJob");
        await State("paused", job.Id, stage);
        Assert.Equal("resumeJob", sent.Last().Type);
        await State("running", job.Id, stage);
        await State("running", job.Id, start.Steps[1].StageId);
        await State("faulted", job.Id, start.Steps[1].StageId);
        await Assert.ThrowsAsync<ControllerUnavailableException>(Start);
        await Control("resetFault");
        await State("faulted", job.Id, start.Steps[1].StageId);
        Assert.Equal("resetFault", sent.Last().Type);
        Assert.Equal(new[] { StageStatus.Completed, StageStatus.Faulted },
            await db.Set<RunStage>().Where(s => s.JobId == job.Id).OrderBy(s => s.Order).Select(s => s.Status).ToArrayAsync());
        Assert.Empty(await db.Set<ActiveDeviceJob>().ToListAsync());
    }
}
