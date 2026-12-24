using IntoChat.Modules.Infrastructure.Cloud;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.Settings.Sections;

internal sealed class DataSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["files", "variables"];

    public Node Render(string pageId, SettingsContext context)
        => SettingsPageRenderer.Render(pageId == "variables" ? VariablesPage(context) : FilesPage(context), context);

    private static SettingsPageModel FilesPage(SettingsContext context)
    {
        var active = context.App.Connections.Rows ?? [];
        var cloud = context.App.Devices.IntoChatCloud;
        var rows = new List<SettingsRowModel>
        {
            new("files:storage", "IntoChat storage", "Uploads, exports and everything Ino saves.", Control: _ => StatusPill(StatusKind.Done, "Connected")),
            new("files:computer", "This computer", "The local disk root this PC shares.", Control: _ => StatusPill(StatusKind.Done, "Connected")),
            new("files:conflicts", "File conflicts", "Keep both versions, or resolve a conflicted revision.",
                Control: _ => Kit.Button("Resolve", new SettingsNavigate("files", "", "conflict"), ButtonVariant.Soft, "git-compare", "files:conflict-sheet", small: true)),
        };
        rows.InsertRange(2, active.Select(c => new SettingsRowModel($"files:mount:{c.Key}", HumanizeMountLabel(c.Key),
            Control: _ => StatusPill(c.Status == IntoChat.Capabilities.Connections.ConnectionStatus.Connected ? StatusKind.Done : StatusKind.Idle, c.Status.ToString()))));

        var summary = new SettingsCustomField(_ => Grid(
            2,
            Space.Sm,
            new MetricTileNode("files-mounts-kpi", "settings", "Locations", $"{2 + active.Length}", Delta: "Local & connected", DeltaTone: "done", StatusLabel: "Ready", StatusTone: "done"),
            new MetricTileNode("files-conflicts-kpi", "settings", "File safety", "Protected", Delta: "Automatic conflict checks", DeltaTone: "neutral", StatusLabel: "Active", StatusTone: "accent")));

        return new SettingsPageModel("files", "Files", "Where your files live and how conflicts are handled.",
            [new SettingsGroupModel("mounts", "Locations", rows), new SettingsGroupModel("intochat-cloud-vfs", "Advanced storage", [BuildCloudVfsRow(cloud)])],
            Leading: [summary]);
    }

    private static SettingsRowModel BuildCloudVfsRow(IntoChatCloudSnapshot? cloud)
    {
        var activeMode = cloud?.Mode ?? IntoChatCloudMode.PrivateMeshOnly;
        var activePolicy = cloud?.ReplicaPolicy ?? DeviceReplicaPolicy.SmartLruCache;
        var modeLabel = activeMode switch { IntoChatCloudMode.ProvisionedCloud => "Cloud sync", IntoChatCloudMode.HybridMeshAndCloud => "Devices + Cloud", _ => "Private devices" };
        var policyLabel = activePolicy switch { DeviceReplicaPolicy.FullReplica => "Keep all offline", DeviceReplicaPolicy.OnDemandStream => "Stream on demand", _ => "Smart cache" };
        var folderSuffix = cloud?.ProjectedLocalFolder is { Length: > 0 } p ? $" · {p}" : " · ~/IntoChat Cloud";
        return new SettingsRowModel("files:cloud-vfs:mode", "Cloud sync & offline cache",
            $"{modeLabel} · {policyLabel} · {cloud?.PairedMeshDeviceCount ?? 0} paired device(s){folderSuffix}",
            Control: _ => Kit.Button("Sync now", new SettingsSyncIntoChatCloud(), ButtonVariant.Soft, "refresh-cw", "files:cloud-vfs:sync", small: true),
            Below: _ => VStack(
                Space.Xs,
                new ActionRowNode([
                    CloudModeButton("files:cloud-vfs:mode:private-mesh", "Private devices", "shield-check", IntoChatCloudMode.PrivateMeshOnly, activeMode, activePolicy),
                    CloudModeButton("files:cloud-vfs:mode:provisioned-cloud", "Cloud sync", "cloud", IntoChatCloudMode.ProvisionedCloud, activeMode, activePolicy),
                    CloudModeButton("files:cloud-vfs:mode:hybrid", "Devices + Cloud", "layers", IntoChatCloudMode.HybridMeshAndCloud, activeMode, activePolicy),
                ], MaxVisible: 3, AutomationName: "Sync mode"),
                new ActionRowNode([
                    CloudPolicyButton("files:cloud-vfs:policy:full", "Keep all offline", "hard-drive", activeMode, DeviceReplicaPolicy.FullReplica, activePolicy),
                    CloudPolicyButton("files:cloud-vfs:policy:lru", "Smart cache", "zap", activeMode, DeviceReplicaPolicy.SmartLruCache, activePolicy),
                    CloudPolicyButton("files:cloud-vfs:policy:stream", "Stream on demand", "radio", activeMode, DeviceReplicaPolicy.OnDemandStream, activePolicy),
                ], MaxVisible: 3, AutomationName: "Offline storage policy")));
    }

    private static Node CloudModeButton(string key, string label, string icon, IntoChatCloudMode mode, IntoChatCloudMode active, DeviceReplicaPolicy policy)
        => Kit.Button(label, new SettingsConfigureIntoChatCloudMode(mode, policy), active == mode ? ButtonVariant.Primary : ButtonVariant.Soft, icon, key, small: true);

    private static Node CloudPolicyButton(string key, string label, string icon, IntoChatCloudMode mode, DeviceReplicaPolicy policy, DeviceReplicaPolicy active)
        => Kit.Button(label, new SettingsConfigureIntoChatCloudMode(mode, policy), active == policy ? ButtonVariant.Primary : ButtonVariant.Soft, icon, key, small: true);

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
