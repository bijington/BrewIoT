using BrewIoT.Shared.Models.V1;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class RecipeEditorTests
{
    [Fact]
    public void PublishedRecipeWithoutProfileHasNoInventedStages()
    {
        var version = new VersionDto(Guid.NewGuid(), Guid.NewGuid(), 1, "published",
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, Guid.NewGuid(), new() { Name = "Manual" });
        Assert.Empty(RecipeEditor.Open(version).Stages);
        var draft = RecipeEditor.Open(version with { Status = "draft" });
        Assert.Empty(draft.Stages);
        draft.Change("add");
        Assert.NotEqual(Guid.Empty, draft.Profile().Id);
        draft.Change("remove", 0);
        Assert.Empty(draft.Profile().Steps);
    }

    [Fact]
    public void MovingStepsPreservesIdentityAndChartUsesElapsedHoldTime()
    {
        var draft = RecipeEditor.Open();
        var primary = draft.Stages[0];
        primary.Hold = "1d 12h";
        primary.Target = "18,125";
        draft.Change("add");
        draft.Stages[1].Hold = "12h";
        draft.Stages[1].Target = "3";
        draft.Change("up", 1);
        var profile = draft.Profile();
        Assert.Equal(primary.Id, profile.Steps[1].Id);
        Assert.Equal(2, profile.Steps[1].Order);
        Assert.Equal(18.125m, profile.Steps[1].TargetC);
        Assert.Equal(129600, profile.Steps[1].DurationSeconds);
        var points = RecipeEditor.Timeline(profile);
        Assert.Equal(0.25, points[1].Start);
        Assert.Equal(1, points[1].End);
        Assert.Equal(0, points[0].Height);
        draft.Change("remove", 0);
        Assert.Equal(primary.Id, Assert.Single(draft.Profile().Steps).Id);
    }

    [Theory]
    [InlineData("0s")]
    [InlineData("-1h")]
    [InlineData("1.5d")]
    [InlineData("30m 2h")]
    [InlineData("99999999999999d")]
    [InlineData("1")]
    public void InvalidHoldIsNotRoundedOrSilentlyAccepted(string text)
    {
        var draft = RecipeEditor.Open();
        draft.Stages[0].Hold = text;
        Assert.Throws<ArgumentException>(() => draft.Profile());
    }

    [Fact]
    public void RejectsInvalidTimingAndUnsupportedStages()
    {
        var draft = RecipeEditor.Open();
        var stage = draft.Stages[0];
        stage.Timeout = "59s";
        Assert.Throws<ArgumentException>(() => draft.Profile());
        stage.Timeout = "1m";
        stage.Phase = "mash";
        Assert.Throws<ArgumentException>(() => draft.Profile());
        stage.Phase = "conditioning";
        stage.Tolerance = "0";
        Assert.Throws<ArgumentException>(() => draft.Profile());
        stage.Tolerance = "0.001";
        Assert.Equal(60, draft.Profile().Steps[0].ReachTimeoutSeconds);
        while (draft.Stages.Count < 32) draft.Change("add");
        Assert.Throws<ArgumentException>(() => draft.Change("add"));
    }

    [SessionFact]
    public async Task SharedEditorExchangesDraftsWithRazor()
    {
        using var session = new OperatorConnection(Environment.GetEnvironmentVariable("BREWIOT_EDITOR_API")!,
            Environment.GetEnvironmentVariable("BREWIOT_EDITOR_TOKEN")!);
        var api = session.Client;
        var web = Assert.Single(await api.SearchAsync("web amber"));
        var draft = RecipeEditor.Open(await api.VersionAsync(web.Id));
        Assert.Equal(2, draft.Stages.Count);
        draft.Change("down", 0);
        draft.Stages[0].Target = "12.345";
        await draft.SaveAsync(api, web.Id, default);
        var other = RecipeEditor.Open();
        other.Name = "Native amber";
        other.Stages[0].Hold = "2d 3h 5m 9s";
        await other.SaveAsync(api, null, default);

        var manual = await api.CreateAsync(new() { Name = "Manual" });
        var editor = RecipeEditor.Open(manual);
        editor.Name = "Manual edit";
        await editor.SaveAsync(api, manual.Id, default);
        Assert.Null((await api.VersionAsync(manual.Id)).Content.Profile);
        editor.Change("add");
        await editor.SaveAsync(api, manual.Id, default);
        editor.Change("remove", 0);
        await editor.SaveAsync(api, manual.Id, default);
        Assert.Empty((await api.VersionAsync(manual.Id)).Content.Profile!.Steps);
    }
}
