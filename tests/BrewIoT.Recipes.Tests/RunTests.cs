using BrewIoT.Server.Data.Contexts;
using System.Text;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Server.Data.Runs;
using BrewIoT.Server.Recipes;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BrewIoT.Recipes.Tests;

public partial class RecipeTests
{
    [Fact]
    public Task SqliteRuns() => WithSqlite(ExerciseRuns);

    [PostgresFact]
    public Task PostgresRuns() => WithPostgres(ExerciseRuns);

    [PostgresFact]
    public Task WritesWaitForConcurrentArchives() => WithPostgres(async factory =>
    {
        await using var db = factory.CreateDbContext();
        await db.Database.MigrateAsync();
        var recipes = new BrewIoT.Server.Data.Recipes.RecipeStore(factory, new Clock());
        var revision = Complete();
        await recipes.AddDraftAsync(revision, recipe);
        await recipes.PublishAsync(revision.Id, revision.ConcurrencyToken);
        var store = new RunStore(factory, new Clock());
        var batch = new BrewBatch(Guid.NewGuid(), revision.Id, "First brew", Now);
        await store.CreateBatchAsync(batch);

        await using var archive = await db.Database.BeginTransactionAsync();
        await db.Set<BeerRecipe>().Where(r => r.Id == recipe.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ArchivedUtc, Now));
        await db.Set<BrewBatch>().Where(b => b.Id == batch.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.Status, BatchStatus.Archived));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var create = store.CreateBatchAsync(batch with { Id = Guid.NewGuid() }, timeout.Token);
        var measure = store.AddMeasurementAsync(new(Guid.NewGuid(), batch.Id, Now, MeasurementType.Ph, 5, "pH"), timeout.Token);
        // Commit only once both writers are blocked on this transaction.
        const string waiting = """
            SELECT count(DISTINCT pid) AS "Value" FROM pg_locks
            WHERE NOT granted AND pg_backend_pid() = ANY(pg_blocking_pids(pid))
            """;
        while (!create.IsCompleted && !measure.IsCompleted &&
            await db.Database.SqlQueryRaw<long>(waiting).SingleAsync(timeout.Token) < 2)
            await Task.Delay(10, timeout.Token);

        await archive.CommitAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => create);
        await Assert.ThrowsAsync<InvalidOperationException>(() => measure);
        Assert.Equal(1, await db.Set<BrewBatch>().CountAsync());
        Assert.False(await db.Set<BatchMeasurement>().AnyAsync());
    });

    static async Task RejectForeignKey(Func<Task> update)
    {
        var error = await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(update);
        Assert.True(error is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.ForeignKeyViolation }
            or Microsoft.Data.Sqlite.SqliteException { SqliteExtendedErrorCode: 787 });
    }

    async Task ExerciseRuns(BrewContextFactory factory)
    {
        await using var setup = factory.CreateDbContext();
        await setup.Database.MigrateAsync();
        var recipes = new BrewIoT.Server.Data.Recipes.RecipeStore(factory, new Clock());
        var published = Complete();
        await recipes.AddDraftAsync(published, recipe);
        await recipes.PublishAsync(published.Id, published.ConcurrencyToken);
        var draft = Complete() with { RevisionNumber = 2 };
        await recipes.AddDraftAsync(draft);

        var store = new RunStore(factory, new Clock());
        var device = new Controller(Guid.NewGuid(), "Tank A", "Pi", "{}", "1", 1);
        var other = device with { Id = Guid.NewGuid(), Name = "Tank B" };
        var policy = await store.RegisterAsync(device);
        await store.RegisterAsync(other);
        Assert.Equal(LossMode.Pause, policy.LossMode);
        var batch = new BrewBatch(Guid.NewGuid(), published.Id, "First brew", Now, ActualOriginalGravity: 1.04321m);
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateBatchAsync(batch with { RecipeVersionId = draft.Id }));
        await store.CreateBatchAsync(batch);
        var second = batch with { Id = Guid.NewGuid(), BatchName = "Second brew" };
        await store.CreateBatchAsync(second);

        Task<ControllerJob> Start(Guid batchId, int revision, Guid? command = null) =>
            store.QueueStartAsync(device.Id, batchId, revision, command ?? Guid.NewGuid(), Now.AddHours(2));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Start(batch.Id, 1));
        var applied = await store.AcknowledgePolicyAsync(device.Id, 1);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            store.RequestPolicyAsync(device.Id, policy.ConcurrencyToken, LossMode.Continue, 45, null));
        var next = await store.RequestPolicyAsync(device.Id, applied.ConcurrencyToken, LossMode.Continue, 45, 3600);
        Assert.Equal(2, next.RevisionNumber);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Start(batch.Id, 1));
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Start(batch.Id, 2));
        await store.AcknowledgePolicyAsync(device.Id, 2);

        // SQLite executes async commands synchronously. Use two independent workers and contexts.
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ControllerJob?> Compete(Guid id) => Task.Run(async () =>
        {
            await gate.Task;
            try { return await Start(id, 2); }
            catch (ControllerUnavailableException) { return null; }
        });
        var contenders = new[] { Compete(batch.Id), Compete(second.Id) };
        gate.SetResult();
        var winner = Assert.Single((await Task.WhenAll(contenders)).OfType<ControllerJob>());
        await using var db = factory.CreateDbContext();
        db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        Assert.Equal(winner, await db.Set<ControllerJob>().SingleAsync());
        Assert.Null(winner.ReportedState);
        Assert.Equal(RequestedState.DispatchPending, winner.RequestedState);
        var lease = await db.Set<ActiveDeviceJob>().SingleAsync();
        Assert.Equal(winner.Id, lease.JobId);
        var command = await db.Set<OutboxCommand>().SingleAsync();
        Assert.Equal(winner.ExecutionSnapshotJson, command.PayloadJson);
        var wire = StartJobWire.Decode(Encoding.UTF8.GetBytes(command.PayloadJson));
        Assert.Equal((winner.Id, device.Id, winner.BatchId, published.Id, published.Profile!.Id, 2),
            (wire.JobId, wire.DeviceId, wire.BatchId, wire.RecipeVersionId, wire.ProfileId, wire.DevicePolicyRevision));
        Assert.DoesNotContain("Cascade", command.PayloadJson);
        Assert.Equal(19.123m, wire.Steps[0].TargetC);
        var stages = await db.Set<RunStage>().OrderBy(s => s.Order).ToArrayAsync();
        Assert.Equal(published.Profile.Steps.Select(s => s.Id), stages.Select(s => s.SourceStepId));
        var jobs = db.Set<ControllerJob>().Where(j => j.Id == winner.Id);
        await RejectForeignKey(() => jobs.ExecuteUpdateAsync(set => set.SetProperty(j => j.ProfileId, draft.Profile!.Id)));
        await RejectForeignKey(() => jobs.ExecuteUpdateAsync(set => set.SetProperty(j => j.DevicePolicyRevision, 3)));
        await RejectForeignKey(() => db.Set<RunStage>().Where(s => s.Id == stages[0].Id)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.SourceStepId, draft.Profile!.Steps[0].Id)));
        await store.AcknowledgePolicyAsync(other.Id, 1);
        await Assert.ThrowsAsync<BatchUnavailableException>(() =>
            store.QueueStartAsync(other.Id, winner.BatchId, 1, Guid.NewGuid(), Now.AddHours(2)));
        await store.MarkUncertainAsync(winner.Id);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Start(batch.Id, 2));
        await Assert.ThrowsAsync<ControllerUnavailableException>(() => store.ArchiveDeviceAsync(device.Id));
        await Assert.ThrowsAsync<BatchUnavailableException>(() => store.ArchiveBatchAsync(winner.BatchId));
        Assert.Equal(lease, await db.Set<ActiveDeviceJob>().SingleAsync());
        Assert.Equal(CommandStatus.Uncertain, (await db.Set<OutboxCommand>().SingleAsync()).Status);

        var boot = Guid.NewGuid();
        var reading = new ControllerReading(Guid.NewGuid(), device.Id, boot, 1, winner.CreatedUtc, winner.CreatedUtc,
            -0.123m, null, 20.001m, 0.1234m, 0, winner.Id, stages[0].Id, 0);
        var started = new JobEvent(Guid.NewGuid(), winner.Id, device.Id, boot, 1, "started", winner.CreatedUtc, winner.CreatedUtc, "{}");
        await store.AppendHistoryAsync(reading, started);
        await Assert.ThrowsAsync<DbUpdateException>(() => store.AppendHistoryAsync(reading with { Id = Guid.NewGuid() }, null));
        await Assert.ThrowsAsync<DbUpdateException>(() => store.AppendHistoryAsync(null, started with { Id = Guid.NewGuid() }));
        await Assert.ThrowsAsync<DbUpdateException>(() => store.AppendHistoryAsync(
            reading with { Id = Guid.NewGuid(), DeviceId = other.Id }, null));
        var gravity = new BatchMeasurement(Guid.NewGuid(), winner.BatchId, Now, MeasurementType.Gravity, 1.034567m, "sg");
        await Assert.ThrowsAsync<ArgumentException>(() => store.AddMeasurementAsync(gravity with { Unit = "C" }));
        await store.AddMeasurementAsync(gravity);

        var report = started with { Id = Guid.NewGuid(), EventType = "completed", OccurredUtc = Now.AddHours(2),
            ReceivedUtc = Now.AddHours(2) };
        await Assert.ThrowsAsync<DbUpdateException>(() => store.RecordTerminalAsync(report, ReportedState.Completed, null));
        Assert.Equal(lease, await db.Set<ActiveDeviceJob>().SingleAsync());
        await store.RecordTerminalAsync(report with { EventSequence = 2 }, ReportedState.Completed, null);
        Assert.False(await db.Set<ActiveDeviceJob>().AnyAsync());
        Assert.Equal(ReportedState.Completed, (await db.Set<ControllerJob>().SingleAsync()).ReportedState);
        Assert.Null((await db.Set<OutboxCommand>().SingleAsync()).AcknowledgedUtc);

        // Force an outbox key collision after a successful run. No partial start can survive.
        await Assert.ThrowsAsync<DbUpdateException>(() => Start(winner.BatchId, 2, command.CommandId));
        Assert.False(await db.Set<ActiveDeviceJob>().AnyAsync());
        Assert.Equal(1, await db.Set<ControllerJob>().CountAsync());
        Assert.Equal(2, await db.Set<RunStage>().CountAsync());
        var again = await Start(winner.BatchId, 2);
        await store.RecordTerminalAsync(report with { Id = Guid.NewGuid(), JobId = again.Id, EventSequence = 3,
            EventType = "cancelled" }, ReportedState.Cancelled, "Operator");
        await store.ArchiveBatchAsync(winner.BatchId);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.AddMeasurementAsync(gravity with { Id = Guid.NewGuid() }));
        await recipes.ArchiveAsync(draft.Id, draft.ConcurrencyToken, default);
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateBatchAsync(batch with { Id = Guid.NewGuid() }));
        await store.ArchiveDeviceAsync(device.Id);
        await Assert.ThrowsAsync<ControllerUnavailableException>(() => Start(second.Id, 2));
        Assert.Equal(BatchStatus.Archived, (await db.Set<BrewBatch>().SingleAsync(b => b.Id == winner.BatchId)).Status);
        Assert.Equal(1.04321m, (await db.Set<BrewBatch>().SingleAsync(b => b.Id == winner.BatchId)).ActualOriginalGravity);
        Assert.Equal(reading, await db.Set<ControllerReading>().SingleAsync());
        Assert.Equal(gravity, await db.Set<BatchMeasurement>().SingleAsync());
        Assert.Equal(3, await db.Set<JobEvent>().CountAsync());
        Assert.Equal(2, await db.Set<ControllerJob>().CountAsync());
        Assert.Equal(2, await db.Set<OutboxCommand>().CountAsync());
        Assert.Equal(3, await db.Set<DevicePolicy>().CountAsync());

        var history = new HistoryStore(factory);
        var start = reading.SampledUtc;
        for (var i = 1; i <= 3; i++)
            await store.AppendHistoryAsync(reading with
            {
                Id = Guid.NewGuid(), Sequence = i + 1, SampledUtc = start.AddSeconds(i * 20),
                LiquidC = i == 1 ? 1.123m : null, FaultFlags = i == 2 ? 1 : 0
            }, null);
        var buckets = await history.SummarizeAsync(device.Id, start, start.AddMinutes(3), 1, default);
        Assert.Equal(2, buckets.Count);
        Assert.Equal(new ReadingSummary(start, 3, 2, -0.123m, 0.5m, 1.123m, 20.001m, true), buckets[0]);
        Assert.Null(buckets[1].Mean);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            history.SummarizeAsync(device.Id, start, start.AddDays(1), 1, default));
        Assert.Equal(3, await history.PruneAsync(device.Id, start.AddMinutes(1), default));
        Assert.Equal(0, await history.PruneAsync(device.Id, start.AddMinutes(1), default));
        Assert.Equal(start.AddMinutes(1), (await db.Set<ControllerReading>().SingleAsync()).SampledUtc);
        Assert.Equal(3, await db.Set<JobEvent>().CountAsync());
    }
}
