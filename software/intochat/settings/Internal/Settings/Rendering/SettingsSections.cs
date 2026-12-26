using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using IntoChat.Software.Settings.Internal.Settings.Sections.Ai;
using IntoChat.Software.Settings.Internal.Settings.Sections.Appearance;
using IntoChat.Software.Settings.Internal.Settings.Sections.Apps;
using IntoChat.Software.Settings.Internal.Settings.Sections.Connections;
using IntoChat.Software.Settings.Internal.Settings.Sections.Devices;
using IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;

namespace IntoChat.Software.Settings.Internal.Settings.Rendering;

internal sealed record SettingsContext(SettingsAppState App, GeneralAppearanceState General, SettingsChildren Children);

internal sealed class SettingsChildren(Func<Signal, Command> sends)
{
    public Node ToggleSwitch(string key, string label, bool isOn, Command? cmd, bool enabled)
        => new Toggle(key, label, isOn, cmd ?? sends(new SettingsSetToggle(key, isOn)), enabled);

    public Node ComboBox(string key, string label, string? selectedId, IReadOnlyList<ComboBoxOption> options, Command? cmd, bool enabled)
        => new Select(key, label, selectedId, options, cmd ?? sends(new SettingsSelect(key)), enabled);

    public Node Form(string key, FormInput[] inputs, string submitLabel, string cancelLabel, Command? onSubmit, bool enabled)
        => SettingsControls.RenderForm(key, inputs, submitLabel, cancelLabel, onSubmit, enabled);

    public Node CheckBox(string key, string label, bool isOn, Command? cmd, bool enabled)
        => new CheckBox(key, label, isOn, cmd ?? sends(new SettingsSetToggle(key, isOn)), enabled);
}

internal interface ISettingsSection
{
    IReadOnlyList<string> Pages { get; }
    Node Render(string pageId, SettingsContext context);
}

internal sealed class SettingsHost(IReadOnlyList<ISettingsSection> sections)
{
    public static SettingsHost Default { get; } = new([
        new AppearanceSection(),
        new CompanionSection(),
        new DevicesSection(),
        new AppsSection(),
        new ConnectionsSection(),
        new AiSection(),
        new VaultSection(),
        new DataSection(),
        new WorkspaceSection(),
        new DangerSection(),
    ]);

    public Node? Render(string pageId, SettingsContext context)
        => sections.FirstOrDefault(s => s.Pages.Contains(pageId, StringComparer.OrdinalIgnoreCase))?.Render(pageId, context);
}

internal sealed record SettingsPageModel(
    string Id,
    string Title,
    string? Subtitle,
    IReadOnlyList<SettingsGroupModel> Groups,
    string? BackLabel = null,
    Func<SettingsContext, Command?>? Back = null,
    bool Danger = false,
    IReadOnlyList<SettingsCustomField>? Leading = null)
{
    public Func<SettingsContext, Node?>? Trailing { get; init; }
}

internal sealed record SettingsGroupModel(
    string Id,
    string Title,
    IReadOnlyList<SettingsRowModel> Rows,
    string? Description = null,
    Func<SettingsContext, Node?>? Trailing = null);

internal sealed record SettingsRowModel(
    string Id,
    string Label,
    string? Detail = null,
    Func<SettingsContext, Node?>? Control = null,
    string? Tag = null,
    string? Icon = null,
    SettingsCustomField? Custom = null)
{
    public Func<SettingsContext, Node?>? Below { get; init; }
}

internal sealed record SettingsCustomField(Func<SettingsContext, Node> Render);

internal static class SettingsPageRenderer
{
    public static Node Render(SettingsPageModel page, SettingsContext context)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new SettingsPageNode(
            page.Id,
            page.Title,
            [
                .. (page.Leading ?? []).Select(field => field.Render(context)),
                .. page.Groups.Select(group => new SettingsSectionNode(
                    group.Id,
                    group.Title,
                    [
                        .. group.Rows.Select(row => row.Custom is { } custom
                            ? custom.Render(context)
                            : new SettingRowNode(row.Id, row.Label, row.Detail, row.Control?.Invoke(context),
                                row.Below?.Invoke(context), row.Icon, row.Tag))
                    ],
                    group.Trailing?.Invoke(context),
                    group.Description))
            ],
            page.Subtitle,
            page.BackLabel,
            page.Back?.Invoke(context),
            Trailing: page.Trailing?.Invoke(context),
            Danger: page.Danger);
    }
}
