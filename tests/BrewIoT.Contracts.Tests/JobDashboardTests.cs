using BrewIoT.Shared.Models.V1;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class JobDashboardTests
{
    static readonly Guid Job = Guid.NewGuid(), Boot = Guid.NewGuid(), Stage = Guid.NewGuid();
    static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    static readonly DeviceSnapshot Running = new(Guid.NewGuid(), true, Now, Job, "running",
        new(Boot, 4, Now, "running", Job, Stage, 31, 0, 2, "holding"),
        new(Boot, 3, Now, Job, Stage, 18.5m, 17m, 19m, 0.25m, 0m, 0),
        new(Job, "Amber", "Primary", 1, 90, 19m, new(Guid.NewGuid(), "startJob", "accepted", Now, null)));

    static JobDashboard View(DeviceSnapshot snapshot) => JobDashboard.From(LiveStatus.From(snapshot));

    [SessionFact]
    public async Task SharedControlsExchangeWithRazor()
    {
        using var session = new OperatorConnection(Environment.GetEnvironmentVariable("BREWIOT_EDITOR_API")!,
            Environment.GetEnvironmentVariable("BREWIOT_EDITOR_TOKEN")!);
        var device = Guid.Parse(Environment.GetEnvironmentVariable("BREWIOT_RUN_DEVICE")!);
        var batch = Guid.Parse(Environment.GetEnvironmentVariable("BREWIOT_RUN_BATCH")!);
        var action = Environment.GetEnvironmentVariable("BREWIOT_RUN_ACTION")!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = deadline.Token;
        if (action == "start")
        {
            var review = await StartReview.CheckAsync(session.Client, device, batch, ct);
            Assert.Contains("Main", review.Summary);
            Assert.Equal(batch, (await session.Client.StartAsync(new(device, batch), review.Policy, ct)).BatchId);
            return;
        }
        await foreach (var status in session.WatchAsync(device, ct))
        {
            var view = JobDashboard.From(status);
            if (view.JobId is not Guid job || !(action switch
                { "pause" => view.Pause, "resume" => view.Resume, "cancel" => view.Cancel, _ => false })) continue;
            Assert.Equal(batch, (await session.Client.JobAsync(job, ct)).BatchId);
            await JobDashboard.ControlAsync(session.Client, job, action, ct);
            return;
        }
        Assert.Fail("No actionable live job.");
    }

    [Fact]
    public void FreshStateDoesNotReviveStaleReadingsOrFaults()
    {
        var view = View(Running with { Latest = Running.Latest! with
            { SampledUtc = Now.AddSeconds(-30), FaultFlags = 8 } });
        Assert.True(view.Pause);
        Assert.DoesNotContain("18.5", view.Temperatures);
        Assert.Contains("Awaiting", view.Outputs);
    }

    [Theory]
    [InlineData("pausePending", "pauseJob", "expired", "running", true, false)]
    [InlineData("resumePending", "resumeJob", "rejected", "paused", false, true)]
    [InlineData("pausePending", "resumeJob", "expired", "running", false, false)]
    [InlineData("pausePending", "pauseJob", "accepted", "running", false, false)]
    public void OnlyMatchingFailedRequestsCanRetry(string intent, string type, string status,
        string state, bool pause, bool resume)
    {
        var snapshot = Running with { RequestedState = intent, Report = Running.Report! with { Status = state },
            Run = Running.Run! with { Command = new(Guid.NewGuid(), type, status, Now, null) } };
        var view = View(snapshot);
        Assert.Equal(pause, view.Pause);
        Assert.Equal(resume, view.Resume);
        var fault = View(snapshot with { Report = snapshot.Report! with { FaultFlags = 1 } });
        Assert.False(fault.Pause || fault.Resume);
    }

    [Fact]
    public void StageAndControlsFollowActualProgress()
    {
        var view = View(Running);
        Assert.True(view.Pause && !view.Resume && view.Cancel);
        Assert.Contains("59s", view.Stage);
        Assert.Contains("Primary", view.Stage);
        Assert.Contains("25", view.Outputs);
        Assert.Contains("ACK", view.Command);
        var paused = View(Running with { Report = Running.Report! with { Status = "paused", StagePhase = null } });
        Assert.True(paused.Resume && !paused.Pause);
        var fault = View(Running with { Report = Running.Report! with { FaultFlags = 8 } });
        Assert.False(fault.Pause);
        Assert.Contains("0x8", fault.Outputs);
    }

    [Fact]
    public void OfflineCancelRemainsUnconfirmedEvenAfterAcknowledgement()
    {
        var offline = Running with { Online = false, Report = null, RequestedState = "cancelPending",
            Run = Running.Run! with { Command = new(Guid.NewGuid(), "cancelJob", "accepted", Now, null) } };
        var view = View(offline);
        Assert.Contains("Cancellation unconfirmed", view.State);
        Assert.False(view.Cancel || view.Resume || view.Pause);
        Assert.DoesNotContain("25", view.Outputs);
        Assert.True(View(offline with { RequestedState = "dispatchUncertain" }).Cancel);
        Assert.False(View(offline with { ActiveJobId = null }).Cancel);
    }

    [Fact]
    public void StaleOrUnrelatedReadingsCannotDriveTheDisplay()
    {
        var stale = View(Running with { Latest = Running.Latest! with { BootId = Guid.NewGuid() } });
        Assert.Contains("Liquid —", stale.Temperatures);
        Assert.Contains("Awaiting", stale.Outputs);
        var pending = View(Running with { Report = null });
        Assert.False(pending.Pause || pending.Resume);
        Assert.Contains("unconfirmed", pending.State);
    }
}
