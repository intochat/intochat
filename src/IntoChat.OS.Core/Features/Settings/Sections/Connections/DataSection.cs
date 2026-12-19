using DigitalBrain.UI;
using IntoChat.OS.Modules.Infrastructure.Cloud;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

/// <summary>Files and stored values: where the brain's data lives and what it uses for work.</summary>
internal sealed class DataSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["files", "variables"];

    public Node Render(string pageId, SettingsContext context) => pageId switch
    {
        "variables" => SettingsPageRenderer.Render(VariablesPage(context), context),
        _ => SettingsPageRenderer.Render(FilesPage(context), context),
    };

    private static SettingsPageModel FilesPage(SettingsContext context)
    {
        var active = context.App.Connections.Rows ?? [];
        var cloud = context.App.Devices.IntoChatCloud;
        var activeMode = cloud?.Mode ?? IntoChatCloudMode.PrivateMeshOnly;
        var activePolicy = cloud?.ReplicaPolicy ?? DeviceReplicaPolicy.SmartLruCache;

        var rows = new List<SettingsRowModel>
        {
            new("files:storage", "IntoChat storage", "Uploads, exports and everything Ino saves.",
                Control: _ => StatusPill(StatusKind.Done, "Connected")),
            new("files:computer", "This computer", "The local disk root this PC shares.",
                Control: _ => StatusPill(StatusKind.Done, "Connected")),
            new("files:conflicts", "File conflicts", "Keep both versions, or resolve a conflicted revision.",
                Control: _ => SoftButton("Resolve", "git-compare")
                    .Key("files:conflict-sheet")
                    .Small()
                    .Sends(new SettingsNavigate("files", "", "conflict"))),
        };
        rows.InsertRange(2, active.Select(connection => new SettingsRowModel(
            $"files:mount:{connection.Key}",
            HumanizeMountLabel(connection.Key),
            Control: _ => StatusPill(
                connection.Status == DigitalBrain.Capabilities.Connections.ConnectionStatus.Connected ? StatusKind.Done : StatusKind.Idle,
                connection.Status.ToString()))));

        var modeLabel = activeMode switch
        {
            IntoChatCloudMode.PrivateMeshOnly => "Private devices",
            IntoChatCloudMode.ProvisionedCloud => "Cloud sync",
            IntoChatCloudMode.HybridMeshAndCloud => "Devices + Cloud",
            _ => "Private devices",
        };
        var policyLabel = activePolicy switch
        {
            DeviceReplicaPolicy.FullReplica => "Keep all offline",
            DeviceReplicaPolicy.SmartLruCache => "Smart cache",
            DeviceReplicaPolicy.OnDemandStream => "Stream on demand",
            _ => "Smart cache",
        };

        var cloudVfsRows = new List<SettingsRowModel>
        {
            new(
                "files:cloud-vfs:mode",
                "Cloud sync & offline cache",
                $"{modeLabel} · {policyLabel} · {cloud?.PairedMeshDeviceCount ?? 0} paired device(s)" +
                (cloud?.ProjectedLocalFolder is { Length: > 0 } projected ? $" · {projected}" : " · ~/IntoChat Cloud"),
                Control: _ => SoftButton("Sync now", "refresh-cw")
                    .Key("files:cloud-vfs:sync")
                    .Small()
                    .Sends(new SettingsSyncIntoChatCloud()),
                Below: _ => VStack(Space.Xs)[
                    OverflowSafeActionRow(
                    [
                        (activeMode == IntoChatCloudMode.PrivateMeshOnly
                            ? PrimaryButton("Private devices", "shield-check")
                            : SoftButton("Private devices", "shield-check"))
                            .Key("files:cloud-vfs:mode:private-mesh")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.PrivateMeshOnly, activePolicy))
                            .ToNode(),
                        (activeMode == IntoChatCloudMode.ProvisionedCloud
                            ? PrimaryButton("Cloud sync", "cloud")
                            : SoftButton("Cloud sync", "cloud"))
                            .Key("files:cloud-vfs:mode:provisioned-cloud")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.ProvisionedCloud, activePolicy))
                            .ToNode(),
                        (activeMode == IntoChatCloudMode.HybridMeshAndCloud
                            ? PrimaryButton("Devices + Cloud", "layers")
                            : SoftButton("Devices + Cloud", "layers"))
                            .Key("files:cloud-vfs:mode:hybrid")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.HybridMeshAndCloud, activePolicy))
                            .ToNode(),
                    ], maxVisible: 3, automationName: "Sync mode"),
                    OverflowSafeActionRow(
                    [
                        (activePolicy == DeviceReplicaPolicy.FullReplica
                            ? PrimaryButton("Keep all offline", "hard-drive")
                            : SoftButton("Keep all offline", "hard-drive"))
                            .Key("files:cloud-vfs:policy:full")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.FullReplica))
                            .ToNode(),
                        (activePolicy == DeviceReplicaPolicy.SmartLruCache
                            ? PrimaryButton("Smart cache", "zap")
                            : SoftButton("Smart cache", "zap"))
                            .Key("files:cloud-vfs:policy:lru")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.SmartLruCache))
                            .ToNode(),
                        (activePolicy == DeviceReplicaPolicy.OnDemandStream
                            ? PrimaryButton("Stream on demand", "radio")
                            : SoftButton("Stream on demand", "radio"))
                            .Key("files:cloud-vfs:policy:stream")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.OnDemandStream))
                            .ToNode(),
                    ], maxVisible: 3, automationName: "Offline storage policy")
                ]),
        };

        var summary = new SettingsCustomField(_ => Grid(2, Space.Sm)[
            MetricTile("files-mounts-kpi", "settings", "Locations", $"{2 + active.Length}", delta: "Local & connected", deltaTone: "done", statusLabel: "Ready", statusTone: "done"),
            MetricTile("files-conflicts-kpi", "settings", "File safety", "Protected", delta: "Automatic conflict checks", deltaTone: "neutral", statusLabel: "Active", statusTone: "accent")
        ]);

        return new SettingsPageModel(
            "files",
            "Files",
            "Where your files live and how conflicts are handled.",
            [
                new SettingsGroupModel("mounts", "Locations", rows),
                new SettingsGroupModel("intochat-cloud-vfs", "Advanced storage", cloudVfsRows),
            ],
            Leading: [summary]);
    }

    private static string HumanizeMountLabel(string rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            return "Connected drive";
        }
        var parts = rawKey.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3 && parts[0].Equals("owner", StringComparison.OrdinalIgnoreCase))
        {
            var platform = parts[2];
            return char.ToUpperInvariant(platform[0]) + platform[1..] + " device";
        }
        return rawKey;
    }

    private static SettingsPageModel VariablesPage(SettingsContext context)
    {
        var state = context.App.Workspace;
        IReadOnlyList<string>[] rows =
        [
            .. (state.Variables ?? []).Select(static variable => (IReadOnlyList<string>)
            [
                variable.Key,
                SettingsRules.RedactSecretDisplay(variable.Key, variable.Value),
                "This brain",
            ]),
        ];

        return new SettingsPageModel(
            "variables",
            "Variables and secrets",
            "Values and credentials apps and Ino use for work.",
            [
                new SettingsGroupModel("entries", "Values",
                [
                    new SettingsRowModel("variables:table", "Variables and secrets",
                        Custom: new SettingsCustomField(_ => Table(
                            "Variables and secrets",
                            ["Name", "Value", "Scope"],
                            rows,
                            sourceNeuronUri: "neuron://local/os.settings/settings"))),
                ]),
            ]);
    }
}
