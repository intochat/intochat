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
            connection.Key,
            Control: _ => StatusPill(
                connection.Status == DigitalBrain.Capabilities.Connections.ConnectionStatus.Connected ? StatusKind.Done : StatusKind.Idle,
                connection.Status.ToString()))));

        var cloudVfsRows = new List<SettingsRowModel>
        {
            new(
                "files:cloud-vfs:mode",
                "IntoChat Cloud Virtual Filesystem",
                $"Mode: {activeMode} · Replica policy: {activePolicy} · {cloud?.PairedMeshDeviceCount ?? 0} Mesh peer(s)" +
                (cloud?.ProjectedLocalFolder is { Length: > 0 } projected ? $" · {projected}" : " · ~/IntoChat Cloud"),
                Control: _ => SoftButton("Sync now", "refresh-cw")
                    .Key("files:cloud-vfs:sync")
                    .Small()
                    .Sends(new SettingsSyncIntoChatCloud()),
                Below: _ => VStack(Space.Xs)[
                    OverflowSafeActionRow(
                    [
                        (activeMode == IntoChatCloudMode.PrivateMeshOnly
                            ? PrimaryButton("Private Mesh Only", "shield-check")
                            : SoftButton("Private Mesh Only", "shield-check"))
                            .Key("files:cloud-vfs:mode:private-mesh")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.PrivateMeshOnly, activePolicy))
                            .ToNode(),
                        (activeMode == IntoChatCloudMode.ProvisionedCloud
                            ? PrimaryButton("Provisioned Cloud", "cloud")
                            : SoftButton("Provisioned Cloud", "cloud"))
                            .Key("files:cloud-vfs:mode:provisioned-cloud")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.ProvisionedCloud, activePolicy))
                            .ToNode(),
                        (activeMode == IntoChatCloudMode.HybridMeshAndCloud
                            ? PrimaryButton("Hybrid Mesh + Cloud", "layers")
                            : SoftButton("Hybrid Mesh + Cloud", "layers"))
                            .Key("files:cloud-vfs:mode:hybrid")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(IntoChatCloudMode.HybridMeshAndCloud, activePolicy))
                            .ToNode(),
                    ], maxVisible: 3, automationName: "IntoChat Cloud VFS mode"),
                    OverflowSafeActionRow(
                    [
                        (activePolicy == DeviceReplicaPolicy.FullReplica
                            ? PrimaryButton("Full Replica", "hard-drive")
                            : SoftButton("Full Replica", "hard-drive"))
                            .Key("files:cloud-vfs:policy:full")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.FullReplica))
                            .ToNode(),
                        (activePolicy == DeviceReplicaPolicy.SmartLruCache
                            ? PrimaryButton("Smart LRU Cache", "zap")
                            : SoftButton("Smart LRU Cache", "zap"))
                            .Key("files:cloud-vfs:policy:lru")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.SmartLruCache))
                            .ToNode(),
                        (activePolicy == DeviceReplicaPolicy.OnDemandStream
                            ? PrimaryButton("On-Demand Stream", "radio")
                            : SoftButton("On-Demand Stream", "radio"))
                            .Key("files:cloud-vfs:policy:stream")
                            .Small()
                            .Sends(new SettingsConfigureIntoChatCloudMode(activeMode, DeviceReplicaPolicy.OnDemandStream))
                            .ToNode(),
                    ], maxVisible: 3, automationName: "Device replica policy")
                ]),
        };

        var summary = new SettingsCustomField(_ => Grid(2, Space.Sm)[
            MetricTile("files-mounts-kpi", "settings", "Storage Locations", $"{2 + active.Length}", delta: "Local + connected mounts", deltaTone: "done", statusLabel: "Mounted", statusTone: "done"),
            MetricTile("files-conflicts-kpi", "settings", "Conflict Resolution", "Policy active", delta: "Fail · Rename · Overwrite", deltaTone: "neutral", statusLabel: "Protected", statusTone: "accent")
        ]);

        return new SettingsPageModel(
            "files",
            "Files",
            "Where your files live and how conflicts are handled.",
            [
                new SettingsGroupModel("mounts", "Locations", rows),
                new SettingsGroupModel("intochat-cloud-vfs", "IntoChat Cloud VFS", cloudVfsRows),
            ],
            Leading: [summary]);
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
