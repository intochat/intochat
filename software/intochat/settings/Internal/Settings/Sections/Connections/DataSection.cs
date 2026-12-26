using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.UI;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Connections;

internal sealed class DataSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["files", "variables"];

    public Node Render(string pageId, SettingsContext context)
        => SettingsPageRenderer.Render(pageId == "variables" ? VariablesPage(context) : FilesPage(context), context);

    private static SettingsPageModel FilesPage(SettingsContext context)
    {
        var active = context.App.Connections.Rows ?? [];
        var rows = new List<SettingsRowModel>
        {
            new("files:storage", "IntoChat storage", "Uploads, exports and everything Ino saves.", Control: _ => StatusPill(StatusKind.Done, "Connected")),
            new("files:computer", "This computer", "The local disk root this PC shares.", Control: _ => StatusPill(StatusKind.Done, "Connected")),
            new("files:conflicts", "File conflicts", "Keep both versions, or resolve a conflicted revision.",
                Control: _ => Kit.Button("Resolve", new SettingsNavigate("files", "", "conflict"), ButtonVariant.Soft, "git-compare", "files:conflict-sheet", small: true)),
        };
        rows.InsertRange(2, active.Select(c => new SettingsRowModel($"files:mount:{c.Key}", HumanizeMountLabel(c.Key),
            Control: _ => StatusPill(c.Status == IntoChat.Sdk.Connectors.Connections.ConnectionStatus.Connected ? StatusKind.Done : StatusKind.Idle, c.Status.ToString()))));

        var summary = new SettingsCustomField(_ => Grid(
            2,
            Space.Sm,
            new MetricTileNode("files-mounts-kpi", "settings", "Locations", $"{2 + active.Length}", Delta: "Local & connected", DeltaTone: "done", StatusLabel: "Ready", StatusTone: "done"),
            new MetricTileNode("files-conflicts-kpi", "settings", "File safety", "Protected", Delta: "Automatic conflict checks", DeltaTone: "neutral", StatusLabel: "Active", StatusTone: "accent")));

        return new SettingsPageModel("files", "Files", "Where your files live and how conflicts are handled.",
            [new SettingsGroupModel("mounts", "Locations", rows)],
            Leading: [summary]);
    }

    private static string HumanizeMountLabel(string rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey)) { return "Connected drive"; }
        var parts = rawKey.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 && parts[0].Equals("owner", StringComparison.OrdinalIgnoreCase)
            ? char.ToUpperInvariant(parts[2][0]) + parts[2][1..] + " device"
            : rawKey;
    }

    private static SettingsPageModel VariablesPage(SettingsContext context)
    {
        IReadOnlyList<string>[] rows =
        [
            .. (context.App.Workspace.Variables ?? []).Select(static v => (IReadOnlyList<string>)[v.Key, SettingsRules.RedactSecretDisplay(v.Key, v.Value), "This brain"]),
        ];
        return new SettingsPageModel("variables", "Variables and secrets", "Values and credentials apps and Ino use for work.", [
            new SettingsGroupModel("entries", "Values", [
                new SettingsRowModel("variables:table", "Variables and secrets",
                    Custom: new SettingsCustomField(_ => new DataTable("Variables and secrets", ["Name", "Value", "Scope"], rows, "neuron://local/os.settings/settings"))),
            ]),
        ]);
    }
}
