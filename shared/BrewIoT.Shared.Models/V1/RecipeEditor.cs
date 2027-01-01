using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace BrewIoT.Shared.Models.V1;

// Strings keep incomplete input intact across previews and stage moves on both clients.
public sealed class StageInput
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? Name { get; set; }
    public string? Phase { get; set; } = "fermentation";
    public string? Target { get; set; } = "18";
    public string? Hold { get; set; } = "7d";
    public string? Tolerance { get; set; } = "0.5";
    public string? Mode { get; set; } = "auto";
    public string? Timing { get; set; } = "fromTarget";
    public string? Stabilise { get; set; } = "60s";
    public string? Timeout { get; set; }

    public static string Duration(long seconds)
    {
        var parts = new List<string>();
        foreach (var (size, unit) in Units)
        {
            if (seconds >= size) parts.Add($"{seconds / size}{unit}");
            seconds %= size;
        }
        return parts.Count == 0 ? "0s" : string.Join(" ", parts);
    }

    static readonly (int Size, char Unit)[] Units = [(86400, 'd'), (3600, 'h'), (60, 'm'), (1, 's')];

    static long Seconds(string? text, string label)
    {
        long total = 0;
        var previous = int.MaxValue;
        var parts = (text ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            var size = Units.FirstOrDefault(u => u.Unit == part[^1]).Size;
            if (size == 0 || size >= previous ||
                !long.TryParse(part.AsSpan(0, part.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ||
                count > (long.MaxValue / TimeSpan.TicksPerSecond - total) / size)
                throw new ArgumentException($"{label} needs a duration such as 2d 6h or 30m.");
            total += count * size;
            previous = size;
        }
        if (parts.Length == 0) throw new ArgumentException($"{label} is required.");
        return total;
    }

    static decimal Degrees(string? value, string label)
    {
        if (!decimal.TryParse(value?.Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign |
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ||
            number is < -273.15m or > 2147483.647m || decimal.Round(number, 3) != number)
            throw new ArgumentException($"{label} needs a temperature with up to three decimal places.");
        return number;
    }

    internal FermentationStepDto Read(int order)
    {
        var label = $"Stage {order}";
        var hold = Seconds(Hold, label + " hold");
        var stable = Seconds(Stabilise, label + " stabilisation");
        long? timeout = string.IsNullOrWhiteSpace(Timeout) ? null : Seconds(Timeout, label + " reach timeout");
        var tolerance = Degrees(Tolerance, label + " tolerance");
        if (string.IsNullOrWhiteSpace(Name) || Name.Trim().Length > 200)
            throw new ArgumentException($"{label} needs a name of 1–200 characters.");
        if (hold == 0 || tolerance <= 0) throw new ArgumentException($"{label} needs a positive hold and tolerance.");
        if (timeout == 0 || timeout < stable)
            throw new ArgumentException($"{label} reach timeout must be positive and cover stabilisation.");
        if (Phase is not ("fermentation" or "conditioning" or "coldCrash") ||
            Mode is not ("heat" or "cool" or "auto") || Timing is not ("fromTarget" or "fromStageStart"))
            throw new ArgumentException($"{label} has an unsupported phase or mode.");
        return new() { Id = Id, Order = order, Name = Name.Trim(), Phase = Phase, TargetC = Degrees(Target, label),
            ToleranceC = tolerance, DurationSeconds = hold, ControlMode = Mode, TimingMode = Timing,
            StabilisationSeconds = stable, ReachTimeoutSeconds = timeout };
    }

    public static StageInput From(FermentationStepDto stage) => new()
    {
        Id = stage.Id, Name = stage.Name, Phase = stage.Phase, Mode = stage.ControlMode, Timing = stage.TimingMode,
        Target = stage.TargetC.ToString(CultureInfo.InvariantCulture), Hold = Duration(stage.DurationSeconds),
        Tolerance = stage.ToleranceC.ToString(CultureInfo.InvariantCulture), Stabilise = Duration(stage.StabilisationSeconds),
        Timeout = stage.ReachTimeoutSeconds is long seconds ? Duration(seconds) : null
    };
}

public sealed record TimelinePoint(int Order, double Start, double End, double Height, decimal Target);

public sealed class RecipeEditor
{
    public Guid Token { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? Notes { get; set; }
    public Guid ProfileId { get; set; } = Guid.NewGuid();
    public string? ProfileName { get; set; } = "Fermentation";
    public string? ProfileNotes { get; set; }
    public List<StageInput> Stages { get; set; } = [];

    public static RecipeEditor Open(VersionDto? version = null)
    {
        var content = version?.Content;
        var profile = content?.Profile;
        return new()
        {
            Name = content?.Name, Description = content?.Description, Notes = content?.Notes,
            ProfileId = profile?.Id ?? (version == null ? Guid.NewGuid() : Guid.Empty), ProfileName = profile?.Name ?? "Fermentation",
            ProfileNotes = profile?.Notes, Token = version?.ConcurrencyToken ?? Guid.Empty,
            Stages = profile?.Steps.Select(StageInput.From).ToList() ??
                (version != null ? [] : [new() { Name = "Primary" }])
        };
    }

    public void Change(string action, int index = -1)
    {
        if (action == "add" && Stages.Count < 32)
        {
            if (ProfileId == Guid.Empty) ProfileId = Guid.NewGuid();
            Stages.Add(new() { Name = $"Stage {Stages.Count + 1}", Target = Stages.LastOrDefault()?.Target ?? "18" });
            return;
        }
        if (index < 0 || index >= Stages.Count) throw new ArgumentException("Use up to 32 stages.");
        if (action == "remove") { Stages.RemoveAt(index); return; }
        var next = action switch { "up" => index - 1, "down" => index + 1, _ => -1 };
        if (next < 0 || next >= Stages.Count) throw new ArgumentException("Cannot move this stage.");
        (Stages[index], Stages[next]) = (Stages[next], Stages[index]);
    }

    public FermentationProfileDto Profile()
    {
        if (Stages.Count > 32) throw new ArgumentException("Use up to 32 fermentation stages.");
        if (string.IsNullOrWhiteSpace(ProfileName)) throw new ArgumentException("Enter a profile name.");
        return new() { Id = ProfileId, Name = ProfileName.Trim(), Notes = Optional(ProfileNotes),
            Steps = Stages.Select((s, i) => s.Read(i + 1)).ToList() };
    }

    public static string? Optional(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    public async Task<Guid> SaveAsync(OperatorClient client, Guid? id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Name)) throw new ArgumentException("Enter a recipe name.");
        if (id is Guid existing && ProfileId == Guid.Empty && Stages.Count == 0)
        {
            Token = (await client.EditMetadataAsync(existing, new(Token, Name.Trim(), Optional(Description),
                Optional(Notes)), ct)).ConcurrencyToken;
            return existing;
        }
        var profile = Profile();
        if (id == null)
            return (await client.CreateAsync(new() { Name = Name.Trim(), Description = Optional(Description),
                Notes = Optional(Notes), Profile = profile }, ct)).Id;
        var saved = await client.SaveDraftAsync(id.Value, new(Token, Name.Trim(), Optional(Description),
            Optional(Notes), profile), ct);
        Token = saved.ConcurrencyToken;
        return id.Value;
    }

    public static string Error(Exception ex) => ex switch
    {
        ArgumentException => ex.Message,
        HttpRequestException { StatusCode: HttpStatusCode.Conflict } => "This revision or batch changed or is locked. Reload before trying again.",
        HttpRequestException { StatusCode: HttpStatusCode.UnprocessableEntity } => "Check the values and any ingredient links to removed stages.",
        _ => OperatorConnection.Describe(ex)
    };

    public static TimelinePoint[] Timeline(FermentationProfileDto profile)
    {
        if (profile.Steps.Count == 0) return [];
        var total = profile.Steps.Sum(s => s.DurationSeconds);
        var min = profile.Steps.Min(s => s.TargetC);
        var range = profile.Steps.Max(s => s.TargetC) - min;
        long start = 0;
        var result = new List<TimelinePoint>();
        foreach (var step in profile.Steps)
        {
            var end = start + step.DurationSeconds;
            result.Add(new(step.Order, (double)start / total, (double)end / total,
                range == 0 ? 0.5 : (double)((step.TargetC - min) / range), step.TargetC));
            start = end;
        }
        return result.ToArray();
    }
}
