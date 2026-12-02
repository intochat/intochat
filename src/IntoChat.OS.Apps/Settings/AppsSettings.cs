/*
# AppsSettings
Sub-screen for installed applications and per-app settings under System Settings.
*/
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

// Settings > Apps: the installed apps, and one page per app. The page's frame (header, About) comes from the app catalog; an
// app with settings of its own hosts an IAppSettings neuron whose sections the page draws and hands each change back to.
public sealed record AppsSettingsState(
    string Section = "apps",
    string? SubPage = null,
    AppTile[]? Apps = null,
    string[]? DeployedUnits = null,
    AppSettingsPage? Page = null,
    string ToolQuery = "",
    string? Error = null,
    string? OpenSchema = null)
{
    public AppsSettingsState() : this(Section: "apps") { }
}

[Neuron("settings.apps")]
public sealed class AppsSettings : AggregateScreen<AppsSettingsState>
{
    public const string TogglePrefix = "app-toggle-";

    private IInstalledApps? InstalledApps => OptionalNeuron<IInstalledApps>(IInstalledApps.DefaultKey);
    private ISynapseStudio? SynapseStudio => OptionalNeuron<ISynapseStudio>("ino/synapses");

    private T? OptionalNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    public AppsSettings() { }

    protected override string Title => "Apps";

    private ILogger Log => GetLogger();


    public Task<AppsSettingsState> ReadState() => Task.FromResult(State);

    [On] public Task OnSync(SettingsSubScreenSync sync) => Sync(sync.SubPage);
    [On] public Task OnNavigate(SettingsNavigate nav) => Publish(new SettingsSubScreenNavRequested(nav.Section, nav.SubPage, nav.Sheet));
    [On] public Task OnGoBack(SettingsGoBack _) => Publish(new SettingsSubScreenNavRequested(GoBack: true));

    public async Task<SettingsActionResult> Sync(string? subPage)
    {
        var apps = await TryListAppsAsync();
        var next = State with { Section = "apps", SubPage = subPage, Apps = apps, Error = null };
        if (string.IsNullOrWhiteSpace(subPage) || IsBuiltInPage(subPage))
        {
            next = next with { Page = null, ToolQuery = "", DeployedUnits = await TryReadDeployedUnitsAsync() };
        }
        else
        {
            var page = await TryReadPageAsync(subPage);
            if (!string.Equals(subPage, State.SubPage, StringComparison.Ordinal)) { next = next with { ToolQuery = "" }; }
            next = next with { Page = page };
            await FollowTogglesAsync(page);
        }

        await Show(next);
        return new SettingsActionResult(subPage is { Length: > 0 } ? $"Settings · Apps · {TitleOf(next, subPage)}" : "Settings · Apps");
    }

    // A button on an app's page: an action, or a toggle a client sent as a command.
    [On]
    public Task OnApply(SettingsAppSettingApply apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        return ApplyAsync(apply.App, new AppSettingChange(apply.RowId, apply.On));
    }

    [On]
    public Task OnToggled(Toggled toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        var key = SignalChild ?? "";
        if (!key.StartsWith(TogglePrefix, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(State.SubPage)) { return Task.CompletedTask; }
        var row = Uri.UnescapeDataString(key[TogglePrefix.Length..]);
        var current = State.Page?.Sections.SelectMany(static s => s.Rows).FirstOrDefault(r => string.Equals(r.Id, row, StringComparison.Ordinal));
        return current is { Kind: AppSettingRowKind.Toggle } && current.On != toggled.IsOn
            ? ApplyAsync(State.SubPage!, new AppSettingChange(row, toggled.IsOn))
            : Task.CompletedTask;
    }

    // The tool search filters as the person types: no submit button.
    [On]
    public Task OnFilter(SettingsAppFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return Show(State with { ToolQuery = filter.Value?.Trim() ?? "" });
    }

    // A tool's input schema opens under its row from a small link, one at a time.
    [On]
    public Task OnToggleSchema(SettingsAppToggleSchema toggle)
    {
        ArgumentNullException.ThrowIfNull(toggle);
        return Show(State with { OpenSchema = string.Equals(State.OpenSchema, toggle.RowId, StringComparison.Ordinal) ? null : toggle.RowId });
    }
    private async Task ApplyAsync(string app, AppSettingChange change)
    {
        if (string.IsNullOrWhiteSpace(app)) { return; }
        var brain = ResolveBrainId(err => Log.LogDebug(err, "Settings brain id unavailable."));
        if (brain is not { } b) { return; }

        try
        {
            var page = await Brain.Get<IAppSettings>(IAppSettings.NeuronIdOf(b, app)).Apply(change);
            await FollowTogglesAsync(page);
            await Show(State with { Page = page, Error = null });
            await Publish(new SettingsSubScreenOutcome(page.Notice ?? $"Saved {TitleOf(State, app)} settings."));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogWarning(error, "Applying {Row} on {App}'s settings failed.", change.RowId, app);
            await Show(State with { Error = error.Message });
            await Publish(new SettingsSubScreenOutcome(error.Message));
        }
    }

    protected override Node Render(AppsSettingsState state) => AppsSettingsView.Render(
        state,
        Child<IToggleSwitchControl, ToggleSwitchProps>);

    // Ino's memory page and Install from link are Settings' own pages, not apps.
    internal static bool IsBuiltInPage(string subPage) => string.Equals(subPage, "memory", StringComparison.OrdinalIgnoreCase);

    internal static string TitleOf(AppsSettingsState state, string app)
        => state.Apps?.FirstOrDefault(a => string.Equals(a.Id, app, StringComparison.OrdinalIgnoreCase))?.Title ?? app;

    internal static string ToggleKey(string rowId) => TogglePrefix + Uri.EscapeDataString(rowId);


    private async Task FollowTogglesAsync(AppSettingsPage? page)
    {
        foreach (var row in page?.Sections.SelectMany(static s => s.Rows) ?? [])
        {
            if (row.Kind == AppSettingRowKind.Toggle) { await FollowChild<IToggleSwitchControl, Toggled>(ToggleKey(row.Id)); }
        }
    }

    private async Task<AppSettingsPage?> TryReadPageAsync(string app)
    {
        var brain = ResolveBrainId(err => Log.LogDebug(err, "Settings brain id unavailable."));
        if (brain is not { } b) { return null; }

        // An app without settings of its own has no app-settings neuron: its page is the frame alone.
        try { return await Brain.Get<IAppSettings>(IAppSettings.NeuronIdOf(b, app)).Read(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "{App} has no settings of its own.", app);
            return null;
        }
    }

    private async Task<AppTile[]> TryListAppsAsync()
    {
        try
        {
            if (InstalledApps is not { } installed) { return State.Apps ?? []; }
            var tiles = await installed.List();
            return [.. tiles.Where(static t => !ShippedApps.Services.Contains(t.Id)).OrderBy(static t => t.Title, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Installed apps optional."); return State.Apps ?? []; }
    }

    private async Task<string[]> TryReadDeployedUnitsAsync()
    {
        try
        {
            if (SynapseStudio is not { } studio) { return State.DeployedUnits ?? []; }
            var deployed = await studio.List();
            return [.. deployed.Select(d => d.SourceKey).Where(k => !string.IsNullOrWhiteSpace(k)).OrderBy(k => k, StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "SynapseStudio optional."); return State.DeployedUnits ?? []; }
    }
}
