using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps;

// Every app has a page under Settings > Apps. The page's frame (header, About) comes from the app catalog; an app that has
// settings of its own adds sections by hosting an IAppSettings neuron of type "app-settings.{app}". The sections are data:
// the Settings app renders them, and hands each change back to the app's neuron, which owns and enforces it.
public interface IAppSettings
{
    const string TypePrefix = "app-settings.";

    static string TypeNameOf(string app) => TypePrefix + app;

    static NeuronId NeuronIdOf(BrainId brain, string app) => new(brain, TypeNameOf(app), $"app-settings/{app}");

    [ReadOnlyCall]
    Task<AppSettingsPage> Read(CancellationToken ct = default);

    Task<AppSettingsPage> Apply(AppSettingChange change, CancellationToken ct = default);
}

// What the app's page shows right now. Status is one line beside the app's name; StatusTone is ok, working, error or neutral.
[GenerateSerializer, Alias("apps.settings-page")]
public sealed record AppSettingsPage(
    [property: Id(0)] AppSettingsSection[] Sections,
    [property: Id(1)] string? Status = null,
    [property: Id(2)] string StatusTone = "neutral",
    [property: Id(3)] string? Notice = null);

// A titled group of rows. A searchable section gets a search box that filters its rows by label and detail.
[GenerateSerializer, Alias("apps.settings-section")]
public sealed record AppSettingsSection(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] AppSettingRow[] Rows,
    [property: Id(3)] bool Searchable = false,
    [property: Id(4)] string? Description = null);

[JsonConverter(typeof(JsonStringEnumConverter<AppSettingRowKind>))]
[GenerateSerializer, Alias("apps.settings-row-kind")]
public enum AppSettingRowKind
{
    // A label and its value.
    Info = 0,
    // An on/off switch; the change carries the new value.
    Toggle = 1,
    // A button; Danger marks one that removes something.
    Action = 2,
    Danger = 3,
    // A link to another place in the OS (an os:// address in Link).
    Link = 4,
}

// One row. Detail is the secondary line (a tool's description; for a searchable section, its expandable body).
[GenerateSerializer, Alias("apps.settings-row")]
public sealed record AppSettingRow(
    [property: Id(0)] string Id,
    [property: Id(1)] string Label,
    [property: Id(2)] AppSettingRowKind Kind = AppSettingRowKind.Info,
    [property: Id(3)] string? Value = null,
    [property: Id(4)] string? Detail = null,
    [property: Id(5)] bool On = false,
    [property: Id(6)] string? Link = null,
    [property: Id(7)] bool Enabled = true);

// A person's change to one row: a toggle's new value, or an action pressed (On is null).
[GenerateSerializer, Alias("apps.settings-change")]
public sealed record AppSettingChange(
    [property: Id(0)] string RowId,
    [property: Id(1)] bool? On = null);
