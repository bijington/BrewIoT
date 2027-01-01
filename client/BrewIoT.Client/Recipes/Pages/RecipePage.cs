using BrewIoT.Shared.Models.V1;

namespace BrewIoT.Client.Recipes.Pages;

public sealed class RecipePage : OperatorPage
{
    protected override string Describe(Exception error) => RecipeEditor.Error(error);

    VersionDto? version;
    RecipeEditor editor;
    DeviceDto[] controllers = [];
    readonly VerticalStackLayout plot = new() { Spacing = 6 };
    readonly VerticalStackLayout batches = new() { Spacing = 10 };
    bool loaded;
    bool dirty;
    bool Editable => version == null || version.Status == "draft";

    public RecipePage(OperatorClient api, VersionDto? initial) : base(api)
    {
        version = initial;
        editor = RecipeEditor.Open(initial);
        Render();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (loaded) return;
        await RunAsync(async ct =>
        {
            controllers = await Api.DevicesAsync(limit: 100, ct: ct);
            Render();
            if (!Editable) await LoadBatches(0, null, ct);
            loaded = true;
        });
    }

    async Task Open(VersionDto next, CancellationToken ct)
    {
        version = next;
        editor = RecipeEditor.Open(next);
        dirty = false;
        Render();
        await Scroll.ScrollToAsync(0, 0, false);
        if (!Editable) await LoadBatches(0, null, ct);
    }

    static View Field(string label, string? value, Action<string?> change, bool editable = true, bool multiline = false)
    {
        InputView input = multiline ? new Editor { AutoSize = EditorAutoSizeOption.TextChanges, HeightRequest = 90 } : new Entry();
        input.Text = value;
        input.IsReadOnly = !editable;
        input.TextChanged += (_, e) => change(e.NewTextValue);
        return new VerticalStackLayout { Children = { new Label { Text = label }, input } };
    }

    void TextField(string label, string? text, Action<string?> update, bool multiline = false) =>
        Body.Add(Field(label, text, value => { dirty = true; update(value); }, Editable, multiline));

    void Choice(string label, string? selected, string[] keys, string[] labels, Action<string> update)
    {
        Body.Add(new Label { Text = label });
        var picker = new Picker { ItemsSource = labels, SelectedIndex = Array.IndexOf(keys, selected), IsEnabled = Editable };
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0) return;
            dirty = true;
            update(keys[picker.SelectedIndex]);
        };
        Body.Add(picker);
    }

    void Render()
    {
        Body.Clear();
        Title = version == null ? "New recipe" : $"Version {version.RevisionNumber} · {version.Status}";
        Body.Add(Heading(Title));
        TextField("Recipe name", editor.Name, v => editor.Name = v);
        TextField("Description", editor.Description, v => editor.Description = v, true);
        TextField("Recipe notes", editor.Notes, v => editor.Notes = v, true);
        TextField("Profile name", editor.ProfileName, v => editor.ProfileName = v);
        TextField("Profile notes", editor.ProfileNotes, v => editor.ProfileNotes = v, true);
        Body.Add(plot);
        DrawTimeline();
        if (Editable)
            Body.Add(new Label { Text = "Use 7d, 12h, 1h 30m or 60s. From target counts time in band after stabilisation." });
        for (int index = 0; index < editor.Stages.Count; index++) Stage(index);
        if (Editable)
        {
            if (editor.Stages.Count < 32) Body.Add(Move("+ Add stage", "add", -1));
            Body.Add(ActionButton("Update timeline", async _ =>
            {
                DrawTimeline();
                await Scroll.ScrollToAsync(plot, ScrollToPosition.Start, true);
            }));
            Body.Add(ActionButton("Save draft", async ct =>
            {
                var id = await editor.SaveAsync(Api, version?.Id, ct);
                await Open(await Api.VersionAsync(id, ct), ct);
            }));
        }
        if (controllers.Length > 0)
        {
            var device = new Picker { Title = "Controller", ItemsSource = controllers.Select(c => c.Name).ToList() };
            Body.Add(device);
            Body.Add(ActionButton("Check compatibility", async ct =>
            {
                if (device.SelectedIndex < 0) throw new ArgumentException("Select a controller.");
                var profile = editor.Profile();
                try { await Api.CheckProfileAsync(controllers[device.SelectedIndex].Id, profile, ct); }
                catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.UnprocessableEntity or System.Net.HttpStatusCode.Conflict)
                {
                    throw new ArgumentException("Cannot confirm compatibility. Check controller limits, modes and availability.", ex);
                }
                await DisplayAlertAsync("Compatible", "Reported limits support these stages. No job was started.", "OK");
            }));
        }
        if (version != null) Manage(version);
    }

    Button Move(string text, string action, int index) => ActionButton(text, async _ =>
    {
        editor.Change(action, index);
        dirty = true;
        Render();
        await Scroll.ScrollToAsync(plot, ScrollToPosition.Start, false);
    });

    void Stage(int index)
    {
        var step = editor.Stages[index];
        Body.Add(Heading($"Stage {index + 1}"));
        if (Editable)
        {
            var row = new HorizontalStackLayout { Spacing = 6 };
            if (index > 0) row.Add(Move("↑", "up", index));
            if (index + 1 < editor.Stages.Count) row.Add(Move("↓", "down", index));
            row.Add(Move("Remove", "remove", index));
            Body.Add(row);
        }
        TextField("Name", step.Name, v => step.Name = v);
        Choice("Phase", step.Phase, ["fermentation", "conditioning", "coldCrash"],
            ["Fermentation", "Conditioning", "Cold crash"], v => step.Phase = v);
        TextField("Target °C", step.Target, v => step.Target = v);
        TextField("Hold duration", step.Hold, v => step.Hold = v);
        TextField("Tolerance ± °C", step.Tolerance, v => step.Tolerance = v);
        Choice("Control", step.Mode, ["auto", "heat", "cool"], ["Auto", "Heat", "Cool"], v => step.Mode = v);
        Choice("Timer", step.Timing, ["fromTarget", "fromStageStart"], ["From target", "From stage start"], v => step.Timing = v);
        TextField("Stabilisation", step.Stabilise, v => step.Stabilise = v);
        TextField("Reach timeout (optional)", step.Timeout, v => step.Timeout = v);
    }

    void DrawTimeline()
    {
        plot.Clear();
        try
        {
            var profile = editor.Profile();
            plot.Add(Heading("Temperature timeline"));
            plot.Add(new GraphicsView { Drawable = new TemperaturePlot(RecipeEditor.Timeline(profile)), HeightRequest = 115 });
            foreach (var stage in profile.Steps)
                plot.Add(new Label { Text = $"{stage.Order}. {stage.Name} · {stage.TargetC} °C · {StageInput.Duration(stage.DurationSeconds)}" });
            plot.Add(new Label { Text = $"{StageInput.Duration(profile.Steps.Sum(s => s.DurationSeconds))} planned. Reaching and stabilising can extend the run." });
        }
        catch (ArgumentException ex) { plot.Add(new Label { Text = ex.Message }); }
    }

    void Manage(VersionDto saved)
    {
        Body.Add(Heading($"Saved version {saved.RevisionNumber}"));
        Body.Add(ActionButton("Reload saved version", async ct =>
        {
            if (!dirty || await DisplayAlertAsync("Reload?", "Discard unsaved changes?", "Reload", "Keep editing"))
                await Open(await Api.VersionAsync(saved.Id, ct), ct);
        }));
        var name = saved.Content.Name;
        Body.Add(Field("Copy name", name, v => name = v ?? ""));
        CopyRequest Copy()
        {
            if (dirty) throw new ArgumentException("Save the draft before copying.");
            return new(saved.ConcurrencyToken, name.Trim());
        }
        Body.Add(ActionButton("Duplicate recipe", async ct => await Open(await Api.DuplicateAsync(saved.Id, Copy(), ct), ct)));
        if (Editable)
            Body.Add(ActionButton("Publish saved version", async ct =>
            {
                if (dirty) throw new ArgumentException("Save your changes before publishing.");
                if (!await DisplayAlertAsync("Publish?", "This version will become read-only.", "Publish", "Cancel")) return;
                await Api.PublishAsync(saved.Id, new(saved.ConcurrencyToken), ct);
                await Open(await Api.VersionAsync(saved.Id, ct), ct);
            }));
        else
        {
            Body.Add(ActionButton("New draft revision", async ct => await Open(await Api.DraftAsync(saved.Id, Copy(), ct), ct)));
            Body.Add(batches);
        }
        Body.Add(ActionButton("Archive recipe", async ct =>
        {
            if (!await DisplayAlertAsync("Archive recipe?", "Hide all versions from the library?", "Archive", "Cancel")) return;
            await Api.ArchiveRecipeAsync(saved.Id, new(saved.ConcurrencyToken), ct);
            await Navigation.PopAsync();
        }));
    }

    async Task LoadBatches(int offset, BatchDto? selected, CancellationToken ct)
    {
        var revision = version!.Id;
        var items = await Api.LinkedBatchesAsync(revision, offset, ct);
        batches.Clear();
        batches.Add(Heading($"Batches · Version {version.RevisionNumber}"));
        foreach (var item in items)
            batches.Add(ActionButton($"{item.BatchName} · {item.BatchNumber}", token => LoadBatches(offset, item, token)));
        if (offset > 0) batches.Add(ActionButton("Previous", token => LoadBatches(offset - 20, null, token)));
        if (items.Length == 20) batches.Add(ActionButton("Next", token => LoadBatches(offset + 20, null, token)));
        if (selected != null) batches.Add(ActionButton("New batch", token => LoadBatches(0, null, token)));
        string? name = selected?.BatchName, number = selected?.BatchNumber, notes = selected?.Notes;
        batches.Add(Heading(selected == null ? "New batch" : $"Selected · {name}"));
        batches.Add(Field("Batch name", name, v => name = v));
        batches.Add(Field("Number", number, v => number = v));
        batches.Add(Field("Notes", notes, v => notes = v, multiline: true));
        batches.Add(ActionButton(selected == null ? "Create batch" : "Save batch", async token =>
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Enter a batch name.");
            var saved = selected == null ? await Api.CreateBatchAsync(new(revision, name.Trim(), number, notes), token)
                : await Api.EditBatchAsync(selected.Id, new(selected.Version, name.Trim(), number, notes), token);
            await LoadBatches(selected == null ? 0 : offset, saved, token);
        }));
    }

    sealed class TemperaturePlot(TimelinePoint[] points) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF rect)
        {
            canvas.FillColor = Color.FromArgb("#103e39");
            canvas.FillRectangle(rect);
            canvas.StrokeColor = Color.FromArgb("#ffbc64");
            canvas.StrokeSize = 3;
            float? previous = null;
            foreach (var step in points)
            {
                var x = (float)step.Start * rect.Width;
                var y = 12 + (1 - (float)step.Height) * (rect.Height - 24);
                canvas.DrawLine(x, previous ?? y, x, y);
                canvas.DrawLine(x, y, (float)step.End * rect.Width, y);
                previous = y;
            }
        }
    }
}
