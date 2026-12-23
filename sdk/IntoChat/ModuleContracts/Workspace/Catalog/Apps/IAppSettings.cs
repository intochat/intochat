using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.Apps;

public interface IAppSettings
{
    const string TypePrefix = "app-settings.";

    static string TypeNameOf(string app) => TypePrefix + app;

    static NeuronId NeuronIdOf(BrainId brain, string app) => new(brain, TypeNameOf(app), $"app-settings/{app}");

    [Orleans.Concurrency.ReadOnly]
    Task<AppSettingsPage> Read(CancellationToken ct = default);

    Task<AppSettingsPage> Apply(AppSettingChange change, CancellationToken ct = default);
}

[GenerateSerializer, Alias("apps.settings-page")]
public sealed record AppSettingsPage(
    [property: Id(0)] AppSettingsSection[] Sections,
    [property: Id(1)] string? Status = null,
    [property: Id(2)] string StatusTone = "neutral",
    [property: Id(3)] string? Notice = null);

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
    Info = 0,
    Toggle = 1,
    Action = 2,
    Danger = 3,
    Link = 4,
}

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

[GenerateSerializer, Alias("apps.settings-change")]
public sealed record AppSettingChange(
    [property: Id(0)] string RowId,
    [property: Id(1)] bool? On = null);
