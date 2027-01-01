using BrewIoT.Device.Contracts.V1;
using BrewIoT.Server.Data.Contexts;
using BrewIoT.Server.Data.Recipes;
using BrewIoT.Server.Data.Runs;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BrewIoT.Recipes.Tests;

public partial class RecipeTests
{
    sealed class DispatchClock : TimeProvider
    {
        public DateTimeOffset Time = Now.AddHours(1);
        public override DateTimeOffset GetUtcNow() => Time;
    }

    async Task<ControllerJob> SeedRun(BrewContextFactory factory, TimeProvider clock, Guid device)
    {
        var recipes = new RecipeStore(factory, clock);
        var version = Complete();
        await recipes.AddDraftAsync(version, recipe);
        await recipes.PublishAsync(version.Id, version.ConcurrencyToken);
        var runs = new RunStore(factory, clock);
        await runs.RegisterAsync(new Controller(device, "Test", "Sim", "{}", "1", 1));
        await runs.AcknowledgePolicyAsync(device, 1);
        var batch = new BrewBatch(Guid.NewGuid(), version.Id, "Test", clock.GetUtcNow());
        await runs.CreateBatchAsync(batch);
        return await runs.QueueStartAsync(device, batch.Id, 1, Guid.NewGuid(), clock.GetUtcNow().AddMinutes(2));
    }

    sealed class SmokeFactAttribute : FactAttribute
    {
        public SmokeFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("BREWIOT_SMOKE_DB") == null)
                Skip = "Private AppHost dispatch fixture only.";
        }
    }

    [SmokeFact]
    public async Task SeedPrivateBrokerRun()
    {
        var file = Environment.GetEnvironmentVariable("BREWIOT_SMOKE_DB")!;
        Assert.True(File.Exists(file));
        var factory = new BrewContextFactory("Sqlite", $"Data Source={file}", false);
        await using var db = factory.CreateDbContext();
        Assert.Empty(await db.Set<Controller>().ToListAsync());
        var simulator = Guid.Parse(Environment.GetEnvironmentVariable("BREWIOT_SMOKE_SIMULATOR")!);
        var runs = new RunStore(factory, TimeProvider.System);
        var initial = await runs.RegisterAsync(new Controller(simulator,
            "Simulated vessel", "Simulator", "{}", "1.0", 1));
        await runs.RequestPolicyAsync(simulator, initial.ConcurrencyToken, LossMode.Continue, 30, 600);
        await SeedRun(factory, TimeProvider.System, Guid.Parse(Environment.GetEnvironmentVariable("BREWIOT_SMOKE_ID")!));
    }

    [Fact]
    public Task SqlitePolicyDispatch() => WithSqlite(ExercisePolicyDispatch);

    [PostgresFact]
    public Task PostgresPolicyDispatch() => WithPostgres(ExercisePolicyDispatch);

    async Task ExercisePolicyDispatch(BrewContextFactory factory)
    {
        await using var db = factory.CreateDbContext();
        await db.Database.MigrateAsync();
        var clock = new DispatchClock();
        var device = Guid.NewGuid();
        var runs = new RunStore(factory, clock);
        var policy = await runs.RegisterAsync(new Controller(device, "Test", "Sim", "{}", "1", 1));
        var store = new DispatchStore(factory, clock, TimeSpan.FromSeconds(30));
        var connection = Guid.NewGuid();
        var boot = Guid.NewGuid();
        var sent = new List<IDeviceCommand>();
        Task Receive(IDeviceMessage message, bool retained = false) =>
            store.ReceiveAsync(connection, message, retained, (command, _, _) =>
            {
                if (command.Type != "requestState") sent.Add(command);
                return Task.CompletedTask;
            }, default);
        DeviceState Idle(long seq) => new(1, device, boot, Guid.NewGuid(), seq, clock.Time, "idle", null, null, null, 0, 0);
        await Receive(new DeviceHeartbeat(1, device, boot, Guid.NewGuid(), 1, Guid.NewGuid(), clock.Time));
        await Receive(Idle(1));
        Assert.Empty(sent);
        var requested = await runs.RequestPolicyAsync(device, policy.ConcurrencyToken, LossMode.Pause, 30, null);
        await Receive(Idle(2), true);
        await Receive(Idle(1));
        await Receive(Idle(3) with { FaultFlags = 1 });
        Assert.Empty(sent);
        await Receive(Idle(4));
        var command = Assert.IsType<ConfigurePolicyCommand>(Assert.Single(sent));
        Assert.Equal(2, command.RevisionNumber);
        clock.Time = clock.Time.AddSeconds(11);
        await Receive(Idle(5) with { PolicyRevision = 2 });
        Assert.Equal(command, sent[1]);
        var next = await runs.RequestPolicyAsync(device, requested.ConcurrencyToken, LossMode.Continue, 45, null);
        var ack = new Acknowledgement(1, command.CommandId, device, boot, null, true, "accepted", 5, clock.Time);
        await Receive(ack);
        await Receive(ack);
        Assert.NotNull((await db.Set<DevicePolicy>().SingleAsync(p => p.Id == requested.Id)).AcknowledgedUtc);
        Assert.Null((await db.Set<DevicePolicy>().SingleAsync(p => p.Id == next.Id)).AcknowledgedUtc);
        await Receive(Idle(6) with { PolicyRevision = 2 });
        Assert.Equal(3, Assert.IsType<ConfigurePolicyCommand>(sent[2]).RevisionNumber);
        await Receive(ack with { CommandId = next.Id, Accepted = false, ReasonCode = "unsupported", StateSequence = 6 });
        Assert.Equal(CommandStatus.Rejected, (await db.Set<OutboxCommand>().SingleAsync(c => c.CommandId == next.Id)).Status);
        Assert.Null((await db.Set<DevicePolicy>().AsNoTracking().SingleAsync(p => p.Id == next.Id)).AcknowledgedUtc);
    }

    [Fact]
    public Task SqliteDispatch() => WithSqlite(ExerciseDispatch);

    [PostgresFact]
    public Task PostgresDispatch() => WithPostgres(ExerciseDispatch);

    async Task ExerciseDispatch(BrewContextFactory factory)
    {
        await using var db = factory.CreateDbContext();
        await db.Database.MigrateAsync();
        db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        var clock = new DispatchClock();
        var device = Guid.NewGuid();
        var job = await SeedRun(factory, clock, device);
        var connection = Guid.NewGuid();
        var boot = Guid.NewGuid();
        var pulse = new DeviceHeartbeat(1, device, boot, Guid.NewGuid(), 1, Guid.NewGuid(), clock.Time);
        var store = new DispatchStore(factory, clock, TimeSpan.FromSeconds(30));
        var sent = new List<IDeviceCommand>();
        Task Receive(IDeviceMessage message, bool retained = false) =>
            store.ReceiveAsync(connection, message, retained, (command, _, _) =>
            {
                if (command.Type != "requestState") sent.Add(command);
                return Task.CompletedTask;
            }, default);
        DeviceState State(long sequence, string status = "idle") =>
            new(1, device, boot, Guid.NewGuid(), sequence, clock.Time, status, 1,
                status == "idle" ? null : job.Id, null, 0, 0);
        await Receive(State(1));
        await Receive(pulse);
        await Receive(State(2), true);
        await Receive(State(3) with { PolicyRevision = 2 });
        await Receive(State(2));
        Assert.Empty(sent);
        await Receive(State(4));
        var start = Assert.IsType<StartJobCommand>(Assert.Single(sent));
        Assert.Null((await db.Set<ControllerJob>().SingleAsync()).AcceptedUtc);
        clock.Time = clock.Time.AddSeconds(11);
        await store.SweepAsync(default);
        Assert.Equal(RequestedState.DispatchUncertain, (await db.Set<ControllerJob>().SingleAsync()).RequestedState);
        await Assert.ThrowsAsync<ControllerUnavailableException>(() => new RunStore(factory, clock)
            .QueueStartAsync(device, job.BatchId, 1, Guid.NewGuid(), clock.Time.AddMinutes(1)));
        connection = Guid.NewGuid();
        store = new DispatchStore(factory, clock, TimeSpan.FromSeconds(30));
        await Receive(State(5));
        await Receive(pulse);
        Assert.False(await store.OnlineAsync(device, connection, default));
        await Receive(pulse with { Sequence = 2, Timestamp = clock.Time });
        await Receive(State(5));
        Assert.Equal(new[] { start.CommandId, start.CommandId }, sent.Select(c => c.CommandId));
        var cancelId = Guid.NewGuid();
        await store.CancelAsync(device, job.Id, cancelId, clock.Time.AddMinutes(1), default);
        await store.CancelAsync(device, job.Id, cancelId, clock.Time.AddMinutes(1), default);
        clock.Time = clock.Time.AddSeconds(11);
        await Receive(State(6));
        Assert.Equal(2, sent.Count);
        var ack = new Acknowledgement(1, start.CommandId, device, boot, job.Id, true, "ok", 7, clock.Time);
        await Receive(ack);
        await Receive(ack with { Accepted = false });
        Assert.Equal(CommandStatus.Accepted, (await db.Set<OutboxCommand>().SingleAsync(c => c.CommandId == start.CommandId)).Status);
        Assert.Equal(RequestedState.CancelPending, (await db.Set<ControllerJob>().SingleAsync()).RequestedState);
        await Receive(State(8, "running"));
        Assert.Equal(cancelId, sent[2].CommandId);
        await Receive(State(7, "completed"));
        Assert.Single(await db.Set<ActiveDeviceJob>().ToListAsync());
        var e = new DeviceEvent(1, device, boot, Guid.NewGuid(), 10, clock.Time, job.Id, null, "paused", null);
        await Receive(e);
        await Receive(e);
        await Receive(e with { EventId = Guid.NewGuid() });
        Assert.Single(await db.Set<JobEvent>().ToListAsync());
        var sample = new Telemetry(1, device, boot, 2, clock.Time, job.Id, null, 18m, null, 20m, 4000, 0, 0);
        await Receive(sample with { SampledUtc = clock.Time.AddSeconds(6), Sequence = 3 });
        await Receive(sample);
        await Receive(sample with { Sequence = 1 });
        Assert.Equal(0.4m, (await db.Set<ControllerReading>().SingleAsync()).HeatingOutput);
        await Receive(State(9, "cancelled"));
        await Receive(State(8, "running"));
        Assert.Empty(await db.Set<ActiveDeviceJob>().ToListAsync());
        Assert.Equal(ReportedState.Cancelled, (await db.Set<ControllerJob>().SingleAsync()).ReportedState);
        Assert.True(await store.OnlineAsync(device, connection, default));
        await Receive(new Availability(1, device, boot, pulse.SessionId, false));
        Assert.False(await store.OnlineAsync(device, connection, default));
        await Receive(pulse with { SessionId = Guid.NewGuid(), Timestamp = clock.Time });
        Assert.True(await store.OnlineAsync(device, connection, default));
        clock.Time = clock.Time.AddSeconds(31);
        Assert.False(await store.OnlineAsync(device, connection, default));

        var secondId = Guid.NewGuid();
        var second = await new RunStore(factory, clock).QueueStartAsync(device, job.BatchId, 1,
            secondId, clock.Time.AddMinutes(1));
        var reconnect = pulse with { SessionId = Guid.NewGuid() };
        for (var i = 0; i < 5; i++)
        {
            await Receive(reconnect with { Timestamp = clock.Time, Sequence = i + 1 });
            await Receive(State(10 + i, "cancelled"));
            clock.Time = clock.Time.AddSeconds(11);
            await store.SweepAsync(default);
        }
        Assert.Equal(3, sent.Count(c => c.CommandId == secondId));
        clock.Time = clock.Time.AddSeconds(6);
        await store.SweepAsync(default);
        Assert.Equal(CommandStatus.Expired, (await db.Set<OutboxCommand>().SingleAsync(c => c.CommandId == secondId)).Status);
        Assert.Equal(second.Id, (await db.Set<ActiveDeviceJob>().SingleAsync()).JobId);
        await Receive(State(16));
        Assert.Equal(3, sent.Count(c => c.CommandId == secondId));
    }
}
