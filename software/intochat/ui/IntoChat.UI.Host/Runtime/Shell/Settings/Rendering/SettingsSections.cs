using IntoChat.Apps.Settings.Sections;

namespace IntoChat.Apps.Settings;

internal sealed record SettingsContext(SettingsAppState App, GeneralAppearanceState General, SettingsChildren Children);

internal sealed record SettingsChildren(
    Func<string, string, bool, Command?, bool, Node> ToggleSwitch,
    Func<string, string, string?, IReadOnlyList<ComboBoxOption>, Command?, bool, Node> ComboBox,
    Func<string, FormInput[], string, string, Command?, bool, Node> Form,
    Func<string, string, bool, Command?, bool, Node> CheckBox);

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
    Func<SettingsContext, Node?>? Trailing = null,
    bool Danger = false,
    IReadOnlyList<SettingsCustomField>? Leading = null);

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
    Func<SettingsContext, Node?>? Below = null,
    string? Tag = null,
    string? Icon = null,
    SettingsCustomField? Custom = null);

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
