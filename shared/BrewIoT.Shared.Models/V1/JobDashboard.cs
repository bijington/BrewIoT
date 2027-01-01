using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BrewIoT.Shared.Models.Http.V1;

namespace BrewIoT.Shared.Models.V1;

public sealed record StartReview(Guid DeviceId, Guid BatchId, int Policy, string Summary)
{
    public static async Task<StartReview> CheckAsync(OperatorClient api, Guid device, Guid batch, CancellationToken ct)
    {
        var settings = await DeviceSettings.LoadAsync(api, device, ct);
        if (settings.Blocked != null) throw new ArgumentException(settings.Blocked);
        if (!settings.Snapshot.Online || settings.Snapshot.Report == null)
            throw new ArgumentException("Controller offline or stale. Wait for fresh state.");
        var policy = settings.Policy;
        if (settings.Applied != policy.RevisionNumber || policy.LastAcknowledgedRevision != policy.RevisionNumber)
            throw new ArgumentException("Confirm the offline policy and wait for a matching device revision.");
        var selected = await api.BatchAsync(batch, ct);
        var recipe = await api.VersionAsync(selected.RecipeVersionId, ct);
        if (selected.Status is "completed" or "archived" || recipe.Status != "published" ||
            recipe.Content.Profile is not { Steps.Count: > 0 } profile)
            throw new ArgumentException("Choose an open batch with a published profile.");
        await api.PreflightAsync(new(device, batch), policy.RevisionNumber, ct);
        var maximum = policy.LossMode == "continue"
            ? " · " + (policy.ContinueMaxOfflineSeconds is long limit ? $"maximum {StageInput.Duration(limit)} offline" : "no offline time limit") : "";
        var stages = string.Join("\n", profile.Steps.OrderBy(s => s.Order).Select(s =>
            $"{s.Order}. {s.Name} · {s.TargetC} °C · {StageInput.Duration(s.DurationSeconds)}"));
        return new(device, batch, policy.RevisionNumber,
            $"{settings.Device.Name} ({device})\n{selected.BatchName} {selected.BatchNumber} · {recipe.Content.Name} v{recipe.RevisionNumber}\n" +
            $"Policy v{policy.RevisionNumber} · {policy.LossMode} after {policy.LossTimeoutSeconds}s{maximum}\n{stages}");
    }
}

public sealed record JobDashboard(string State, string Batch, string Stage, string Temperatures, string Outputs,
    string Command, Guid? JobId, bool Pause, bool Resume, bool Cancel)
{
    static string Temperature(decimal? value) => value is decimal c ? $"{c:0.###} °C" : "—";

    public static JobDashboard From(LiveStatus update)
    {
        var snapshot = update.Snapshot;
        var active = snapshot?.ActiveJobId;
        var report = snapshot?.Online == true ? snapshot.Report : null;
        var run = snapshot?.Run;
        var sample = snapshot?.Latest;
        var command = run?.Command;
        var retry = command?.Status is "expired" or "rejected";
        var intent = snapshot?.RequestedState;
        var live = snapshot?.Online == true && report != null && report.JobId == active && active.HasValue && report.FaultFlags == 0;
        var stage = run?.DurationSeconds is long duration && report != null
            ? $"Stage {run.Order} · {run.Stage} · {StageInput.Duration(Math.Max(0, duration - report.AccumulatedHoldSeconds))} hold remaining" : "";
        var receipt = command == null ? "" : $"{command.Type} · {command.Status}" +
            (command.AcknowledgedUtc is { } stamp ? $" · ACK {stamp:u}" : " · No device ACK") +
            (command.RejectionReason == null ? "" : $" · {command.RejectionReason}");
        var current = sample != null && report != null && snapshot?.Online == true &&
            report.Timestamp - sample.SampledUtc < TimeSpan.FromSeconds(30) && (!active.HasValue || report.JobId == active) &&
            sample.BootId == report.BootId &&
            sample.JobId == report.JobId && sample.StageId == report.StageId;
        var temperatures = $"Target {Temperature(run?.TargetC ?? (current ? sample?.TargetC : null))} · " +
            $"Liquid {Temperature(current ? sample?.LiquidC : null)} · Ambient {Temperature(current ? sample?.AmbientC : null)}";
        var outputs = current ? $"Heat {sample!.HeatingOutput:P0} · Cool {sample.CoolingOutput:P0} · Sample {sample.SampledUtc:u}" : "Awaiting matching telemetry";
        if (report != null)
        {
            var flags = report.FaultFlags | (current ? sample!.FaultFlags : 0);
            outputs += flags == 0 ? " · No faults reported" : $" · Fault flags 0x{flags:X}";
            live &= flags == 0;
        }
        var state = update.Message;
        if (report?.StagePhase != null) state = report.Status + " · " + state;
        if (active != null && report?.JobId != active) state += " · Job execution unconfirmed";
        return new(state, run?.Batch ?? "", stage, temperatures, outputs, receipt, active,
            live && report?.Status == "running" &&
                (intent == "running" || retry && intent == "pausePending" && command?.Type == "pauseJob"),
            live && report?.Status == "paused" &&
                (intent == "running" || retry && intent == "resumePending" && command?.Type == "resumeJob"),
            active.HasValue && (intent != "cancelPending" || retry));
    }

    public static Task ControlAsync(OperatorClient api, Guid job, string action, CancellationToken ct) => action switch
    {
        "pause" => api.PauseAsync(job, ct),
        "resume" => api.ResumeAsync(job, ct),
        "cancel" => api.CancelAsync(job, ct),
        _ => throw new ArgumentException("Unknown job action.")
    };

    public static string Error(Exception ex) => ex switch
    {
        ArgumentException => ex.Message,
        HttpRequestException { StatusCode: HttpStatusCode.Conflict } => "Controller or batch unavailable. Check the active job, policy and fresh controller state.",
        HttpRequestException { StatusCode: HttpStatusCode.UnprocessableEntity } => "Check the published profile and controller capabilities.",
        _ => OperatorConnection.Describe(ex) + " Check live state before retrying."
    };
}
