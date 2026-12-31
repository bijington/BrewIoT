using BrewIoT.Server.Data.Runs;
using BrewIoT.Server.Recipes;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.Data.Contexts;

public partial class BrewContext
{
    static void ConfigureRuns(ModelBuilder model)
    {
        var device = model.Entity<Controller>();
        var contact = model.Entity<DeviceContact>();
        contact.HasKey(c => c.DeviceId);
        contact.HasOne<Controller>().WithOne().HasForeignKey<DeviceContact>(c => c.DeviceId);
        device.Property(d => d.Version).IsConcurrencyToken();
        device.HasIndex(d => d.ArchivedUtc);
        var policy = model.Entity<DevicePolicy>();
        policy.HasOne<Controller>().WithMany().HasForeignKey(p => p.DeviceId);
        policy.HasAlternateKey(p => new { p.DeviceId, p.RevisionNumber });
        policy.Property(p => p.ConcurrencyToken).IsConcurrencyToken();
        policy.ToTable("DevicePolicy", t => t.HasCheckConstraint("CK_LossPolicy",
            "\"RevisionNumber\" > 0 AND \"LossTimeoutSeconds\" > 0 AND (\"ContinueMaxOfflineSeconds\" IS NULL OR (\"LossMode\" = 'Continue' AND \"ContinueMaxOfflineSeconds\" > 0))"));

        var batch = model.Entity<BrewBatch>();
        batch.Property(b => b.Version).IsConcurrencyToken();
        batch.HasOne<RecipeVersion>().WithMany().HasForeignKey(b => b.RecipeVersionId);
        batch.HasIndex(b => new { b.RecipeVersionId, b.CreatedUtc });
        var measurement = model.Entity<BatchMeasurement>();
        measurement.HasOne<BrewBatch>().WithMany().HasForeignKey(m => m.BatchId);
        measurement.HasIndex(m => new { m.BatchId, m.RecordedUtc });

        var job = model.Entity<ControllerJob>();
        job.HasOne<BrewBatch>().WithMany().HasForeignKey(j => new { j.BatchId, j.RecipeVersionId })
            .HasPrincipalKey(b => new { b.Id, b.RecipeVersionId });
        job.HasOne<FermentationProfile>().WithMany().HasForeignKey(j => new { j.RecipeVersionId, j.ProfileId })
            .HasPrincipalKey("RecipeVersionId", "Id");
        job.HasOne<DevicePolicy>().WithMany().HasForeignKey(j => new { j.DeviceId, j.DevicePolicyRevision })
            .HasPrincipalKey(p => new { p.DeviceId, p.RevisionNumber });
        job.HasIndex(j => new { j.DeviceId, j.CreatedUtc });
        job.HasIndex(j => new { j.BatchId, j.CreatedUtc });
        job.Property(j => j.ConcurrencyToken).IsConcurrencyToken();

        // A revision has at most one fermentation profile.
        var stage = model.Entity<RunStage>();
        stage.HasOne<ControllerJob>().WithMany().HasForeignKey(s => new { s.JobId, s.RecipeVersionId })
            .HasPrincipalKey(j => new { j.Id, j.RecipeVersionId });
        stage.HasOne<FermentationStep>().WithMany().HasForeignKey(s => new { s.RecipeVersionId, s.SourceStepId })
            .HasPrincipalKey("RecipeVersionId", "Id");
        stage.HasIndex(s => new { s.JobId, s.Order }).IsUnique();
        stage.ToTable("RunStage", t => t.HasCheckConstraint("CK_RunStage", "\"Order\" > 0 AND \"AccumulatedHoldSeconds\" >= 0"));

        var lease = model.Entity<ActiveDeviceJob>();
        lease.HasKey(l => l.DeviceId);
        lease.HasIndex(l => l.JobId).IsUnique();
        lease.HasIndex(l => l.BatchId).IsUnique();
        lease.HasOne<Controller>().WithMany().HasForeignKey(l => l.DeviceId);
        lease.HasOne<ControllerJob>().WithMany().HasForeignKey(l => new { l.JobId, l.DeviceId, l.BatchId })
            .HasPrincipalKey(j => new { j.Id, j.DeviceId, j.BatchId });

        var reading = model.Entity<ControllerReading>();
        reading.HasOne<Controller>().WithMany().HasForeignKey(r => r.DeviceId);
        reading.HasOne<ControllerJob>().WithMany().HasForeignKey(r => new { r.JobId, r.DeviceId })
            .HasPrincipalKey(j => new { j.Id, j.DeviceId });
        reading.HasOne<RunStage>().WithMany().HasForeignKey(r => new { r.JobId, r.StageId })
            .HasPrincipalKey(s => new { s.JobId, s.Id });
        reading.HasIndex(r => new { r.DeviceId, r.BootId, r.Sequence }).IsUnique();
        reading.HasIndex(r => new { r.DeviceId, r.SampledUtc });
        reading.HasIndex(r => new { r.JobId, r.SampledUtc });
        reading.ToTable("ControllerReading", t => t.HasCheckConstraint("CK_Reading",
            "\"Sequence\" >= 0 AND (\"StageId\" IS NULL OR \"JobId\" IS NOT NULL) AND \"HeatingOutput\" BETWEEN 0 AND 10000 AND \"CoolingOutput\" BETWEEN 0 AND 10000"));

        var events = model.Entity<JobEvent>();
        events.HasOne<ControllerJob>().WithMany().HasForeignKey(e => new { e.JobId, e.DeviceId })
            .HasPrincipalKey(j => new { j.Id, j.DeviceId });
        events.HasIndex(e => new { e.DeviceId, e.BootId, e.EventSequence }).IsUnique();
        events.HasIndex(e => new { e.JobId, e.OccurredUtc });
        events.ToTable("JobEvent", t => t.HasCheckConstraint("CK_Event", "\"EventSequence\" >= 0"));

        var command = model.Entity<OutboxCommand>();
        command.HasKey(c => c.CommandId);
        command.HasOne<Controller>().WithMany().HasForeignKey(c => c.DeviceId);
        command.HasOne<ControllerJob>().WithMany().HasForeignKey(c => new { c.JobId, c.DeviceId })
            .HasPrincipalKey(j => new { j.Id, j.DeviceId });
        command.HasIndex(c => new { c.Status, c.ExpiresUtc });
        command.ToTable("OutboxCommand", t => t.HasCheckConstraint("CK_Command", "\"Attempts\" >= 0 AND \"ExpiresUtc\" > \"CreatedUtc\""));

        foreach (var entity in model.Model.GetEntityTypes().Where(e => e.ClrType.Namespace == typeof(ControllerJob).Namespace))
            foreach (var fk in entity.GetForeignKeys())
                fk.DeleteBehavior = DeleteBehavior.Restrict;
    }
}
