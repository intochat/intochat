using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;

namespace IntoChat.Software.Settings.Internal.Panes;

internal static class SettingsVaultAndAccessPanes
{
    public static Node RenderVault(
        SettingsShellState s,
        IReadOnlyList<SettingsSchema> contributors)
    {
        var secretRows = new List<Node>();
        foreach (var entry in s.VaultSecrets ?? [])
        {
            secretRows.Add(new SettingRow(
                Key: $"row:secret:{entry.Name}",
                Title: $"{entry.Label} ({entry.MaskedTail})",
                Description: $"Key: {entry.Name} · Revision #{entry.Revision} · Encrypted in PIN-Vault",
                Icon: "key-round",
                Control: Layout.HStack(
                    Space.Xs,
                    new Button(
                        $"btn:rotate-secret:{entry.Name}",
                        "Rotate",
                        Variant: ButtonVariant.Secondary,
                        Icon: "rotate-cw")
                        .Sends(new RotateVaultSecretSignal(entry.Name))
                        .WithSize(ControlSize.Sm),
                    new Button(
                        $"btn:remove-secret:{entry.Name}",
                        "Remove",
                        Variant: ButtonVariant.Ghost,
                        Icon: "trash-2")
                        .Sends(new RemoveVaultSecretSignal(entry.Name))
                        .WithSize(ControlSize.Sm))));
        }

        if (secretRows.Count == 0)
        {
            secretRows.Add(new SettingRow(
                Key: "row:vault-default-hint",
                Title: "PIN-Vault Custody Active",
                Description: "Click + Add Secret to store API keys in an isolated capture-guarded SecureWindow.",
                Icon: "shield-check",
                Control: new Badge("Encrypted", "accent")));
        }

        var children = new List<Node>
        {
            Layout.HStack(
                Space.Sm,
                new Heading("API Keys & Vault", 2, "Encrypted PIN-Vault secrets (+ Add Secret opens isolated SecureWindow)."),
                new Button(
                    "btn:add-secret",
                    "+ Add Secret",
                    Intent: new Intent(IntentKind.OpenWindow, "vault-prompt"),
                    Variant: ButtonVariant.Primary,
                    Icon: "plus")
                    .WithSize(ControlSize.Sm)),
            Layout.Panel(
                key: "panel:vault-secrets",
                title: "Stored PIN-Vault Keys (Masked)",
                child: Layout.VStack(Space.Sm, [.. secretRows])),
        };

        AppendContributors(children, contributors, SettingsSectionId.Vault);

        if (!string.IsNullOrWhiteSpace(s.StatusMessage))
        {
            children.Add(new StatusPill(s.LastActionOk ? StatusKind.Done : StatusKind.Error, s.StatusMessage));
        }

        return Layout.VStack(Space.Lg, [.. children]);
    }

    public static Node RenderApps(SettingsShellState s, IReadOnlyList<SettingsSchema> contributors)
    {
        var rows = new List<Node>();
        if (SettingsCapabilities.IsToggleFlagSupported("apps.narrowed"))
        {
            rows.Add(new SettingRow(
                Key: "row:narrowed-permissions",
                Title: "Narrowed Per-App Permissions",
                Description: "Each software package only accesses the folders and tools you explicitly approve.",
                Control: new Toggle("toggle:narrowed-permissions", "Enabled", s.NarrowedPerAppPermissions, ScreenCommands.Sends(new ToggleSettingFlagSignal("apps.narrowed", !s.NarrowedPerAppPermissions)))));
        }

        if (SettingsCapabilities.IsToggleFlagSupported("apps.shared-memory"))
        {
            rows.Add(new SettingRow(
                Key: "row:shared-memory",
                Title: "Shared Assistant Memory Across Apps",
                Description: "Allows Notes, Tasks, and Chat to reference verified episodic memory.",
                Control: new Toggle("toggle:shared-memory", "Enabled", s.SharedAssistantMemory, ScreenCommands.Sends(new ToggleSettingFlagSignal("apps.shared-memory", !s.SharedAssistantMemory)))));
        }

        if (SettingsCapabilities.IsToggleFlagSupported("apps.ask-destructive"))
        {
            rows.Add(new SettingRow(
                Key: "row:ask-destructive",
                Title: "Ask Before Destructive Tool Actions",
                Description: "Requires 1-click approval before deleting files or pushing git commits.",
                Control: new Toggle("toggle:ask-destructive", "Enabled", s.AskBeforeDestructive, ScreenCommands.Sends(new ToggleSettingFlagSignal("apps.ask-destructive", !s.AskBeforeDestructive)))));
        }

        if (rows.Count == 0)
        {
            rows.Add(new Text("Per-app permission toggles are not configurable in this build.") { Tone = "muted" });
        }

        var children = new List<Node>
        {
            new Heading("Apps & Access", 2, "Per-app narrowed permissions and shared Assistant memory."),
            Layout.Panel(
                key: "panel:apps-access",
                title: "App Custody & Permissions",
                child: Layout.VStack(Space.Sm, [.. rows])),
        };
        AppendContributors(children, contributors, SettingsSectionId.Apps);
        return Layout.VStack(Space.Lg, [.. children]);
    }

    public static Node RenderArtCraft(SettingsShellState s, IReadOnlyList<SettingsSchema> contributors)
    {
        var rows = new List<Node>();
        if (SettingsCapabilities.IsToggleFlagSupported("artcraft.direct-save"))
        {
            rows.Add(new SettingRow(
                Key: "row:artcraft-direct-save",
                Title: "Direct Disk Save on Ctrl+S (Managed Host Mode)",
                Description: "Writes atomically straight back to the opened file with zero browser Downloads.",
                Control: new Toggle("toggle:artcraft-direct-save", "Enabled", s.ArtCraftDirectDiskSave, ScreenCommands.Sends(new ToggleSettingFlagSignal("artcraft.direct-save", !s.ArtCraftDirectDiskSave)))));
        }

        if (SettingsCapabilities.IsToggleFlagSupported("artcraft.sync-theme"))
        {
            rows.Add(new SettingRow(
                Key: "row:artcraft-sync-theme",
                Title: "Sync Owner Name & OS Theme",
                Description: "Pre-fills your name and syncs Light/Dark/Reduce Motion to all 18 studios.",
                Control: new Toggle("toggle:artcraft-sync-theme", "Enabled", s.ArtCraftSyncTheme, ScreenCommands.Sends(new ToggleSettingFlagSignal("artcraft.sync-theme", !s.ArtCraftSyncTheme)))));
        }

        if (SettingsCapabilities.IsToggleFlagSupported("artcraft.mesh-collab"))
        {
            rows.Add(new SettingRow(
                Key: "row:artcraft-mesh-collab",
                Title: "Local / Mesh Collaboration Server",
                Description: "Uses local loopback WebSocket instead of external cloud relay.",
                Control: new Toggle("toggle:artcraft-mesh-collab", "Enabled", s.ArtCraftMeshCollab, ScreenCommands.Sends(new ToggleSettingFlagSignal("artcraft.mesh-collab", !s.ArtCraftMeshCollab)))));
        }

        if (SettingsCapabilities.IsToggleFlagSupported("artcraft.file-assoc"))
        {
            rows.Add(new SettingRow(
                Key: "row:artcraft-file-assoc",
                Title: "Default File Associations (.xlsx -> GridCraft, .figcraft -> FigCraft)",
                Description: "Opens files natively in their paired ArtCraft studio.",
                Control: new Toggle("toggle:artcraft-file-assoc", "Enabled", s.ArtCraftFileAssociations, ScreenCommands.Sends(new ToggleSettingFlagSignal("artcraft.file-assoc", !s.ArtCraftFileAssociations)))));
        }

        if (rows.Count == 0)
        {
            rows.Add(new Text("ArtCraft studio bridge toggles are not configurable in this build.") { Tone = "muted" });
        }

        var children = new List<Node>
        {
            new Heading("ArtCraft Studios", 2, "Managed host studio preferences."),
            Layout.Panel(
                key: "panel:artcraft-settings",
                title: "Managed Host Bridge",
                child: Layout.VStack(Space.Sm, [.. rows])),
        };
        AppendContributors(children, contributors, SettingsSectionId.ArtCraft);
        return Layout.VStack(Space.Lg, [.. children]);
    }

    public static Node RenderFiles(SettingsShellState s, IReadOnlyList<SettingsSchema> contributors)
    {
        var quotaGb = Math.Max(1.0, s.StorageQuotaMb / 1024.0);
        var children = new List<Node>
        {
            Layout.HStack(
                Space.Sm,
                new Heading("Storage & Sovereign Custody", 2, "Unified Postgres-wire persistence, RelateDB property graph, encrypted backups, and storage mounts."),
                new StatusPill(StatusKind.Done, s.ActiveDbEngine)),
            Layout.Panel(
                key: "panel:storage-breakdown",
                title: "Sovereign Storage Breakdown",
                subtitle: "Real-time custody footprint across Postgres-wire brain state, RelateDB .rl graph, columnar OLAP, local AI models, and CAS blobs.",
                child: Layout.VStack(
                    Space.Sm,
                    new MemoryMeter("meter:storage-brain-db", "Brain DB & pgvector (256-D MRL)", Math.Round(s.StorageBrainDbMb / 1024.0, 2), quotaGb, Accent: "primary", Subtitle: $"{s.StorageBrainDbMb:F1} MB · {s.ActiveDbEngine}"),
                    new MemoryMeter("meter:storage-graph", "Knowledge Graph (RelateDB .rl)", Math.Round(s.StorageGraphMb / 1024.0, 2), quotaGb, Accent: "done", Subtitle: $"{s.StorageGraphMb:F1} MB · <1 KB grain header"),
                    new MemoryMeter("meter:storage-columnar", "Columnar OLAP & Telemetry", Math.Round(s.StorageColumnarMb / 1024.0, 2), quotaGb, Accent: "neutral", Subtitle: $"{s.StorageColumnarMb:F1} MB"),
                    new MemoryMeter("meter:storage-models", "Local AI Models (GGUF + ONNX)", Math.Round(s.StorageModelsMb / 1024.0, 2), quotaGb, Accent: "accent", Subtitle: $"{s.StorageModelsMb:F1} MB"),
                    new MemoryMeter("meter:storage-blobs", "CAS Blobs & Attachments", Math.Round(s.StorageBlobsMb / 1024.0, 2), quotaGb, Accent: "neutral", Subtitle: $"{s.StorageBlobsMb:F1} MB"))),
            Layout.Panel(
                key: "panel:storage-backup-dev",
                title: "Encrypted Sovereign Backup",
                subtitle: "AES-256-GCM sovereign custody archives for your local brain state and graphs.",
                child: Layout.VStack(
                    Space.Sm,
                    new SettingRow(
                        Key: "row:storage-export-backup",
                        Title: "Encrypted Sovereign Backup (.intochat-backup)",
                        Description: "Exports Postgres/pgrust snapshot, RelateDB .rl graphs, and CAS manifests with AES-256-GCM.",
                        Control: Layout.HStack(
                            Space.Xs,
                            new Button("btn:export-encrypted-backup", "Export Encrypted Backup", Variant: ButtonVariant.Primary, Icon: "shield-check").Sends(new ExportEncryptedBackupSignal()).WithSize(ControlSize.Sm),
                            new Button("btn:verify-restore-backup", "Verify Archive", Variant: ButtonVariant.Secondary, Icon: "check").Sends(new RestoreEncryptedBackupSignal()).WithSize(ControlSize.Sm))),
                    SettingsCapabilities.OpenPgAdmin
                        ? new SettingRow(
                            Key: "row:storage-open-pgadmin",
                            Title: "Aspire pgAdmin 4 Database Inspector",
                            Description: "Inspect orleans_grain_state, memory_vectors, and relate_graph tables live in development.",
                            Control: new Button("btn:open-pgadmin", "Open pgAdmin", Variant: ButtonVariant.Secondary, Icon: "database").Sends(new OpenPgAdminSignal()).WithSize(ControlSize.Sm))
                        : null!,
                    SettingsCapabilities.ImportSqliteToDataStudio
                        ? new SettingRow(
                            Key: "row:storage-import-sqlite",
                            Title: "DataStudio SQLite (.sqlite) Import",
                            Description: "Read-only import of external .sqlite databases via the demoted sqlite/sqlite provider.",
                            Control: new Button("btn:import-sqlite-datastudio", "Import .sqlite in DataStudio", Variant: ButtonVariant.Secondary, Icon: "folder-open").Sends(new ImportSqliteToDataStudioSignal()).WithSize(ControlSize.Sm))
                        : null!)),
            Layout.Panel(
                key: "panel:files-custody",
                title: "Storage Mounts",
                child: Layout.VStack(
                    Space.Sm,
                    SettingsCapabilities.IsToggleFlagSupported("files.lease-downloads")
                        ? new SettingRow(
                            Key: "row:lease-downloads",
                            Title: "Lease Local Downloads Folder",
                            Description: "Grants Assistant read/open access for GridCraft and Files Explorer.",
                            Control: new Toggle("toggle:lease-downloads", "Leased", s.LeaseDownloadsFolder, ScreenCommands.Sends(new ToggleSettingFlagSignal("files.lease-downloads", !s.LeaseDownloadsFolder))))
                        : null!,
                    SettingsCapabilities.IsToggleFlagSupported("files.mount-gdrive")
                        ? new SettingRow(
                            Key: "row:mount-gdrive",
                            Title: "Mount Google Drive Read/Write",
                            Description: "Shows Drive files alongside local PC files with Source badges.",
                            Control: new Toggle("toggle:mount-gdrive", "Mounted", s.MountGoogleDrive, ScreenCommands.Sends(new ToggleSettingFlagSignal("files.mount-gdrive", !s.MountGoogleDrive))))
                        : null!)),
        };
        AppendContributors(children, contributors, SettingsSectionId.Files);
        if (!string.IsNullOrWhiteSpace(s.StatusMessage))
        {
            children.Add(new StatusPill(s.LastActionOk ? StatusKind.Done : StatusKind.Error, s.StatusMessage));
        }

        return Layout.VStack(Space.Lg, [.. children]);
    }

    internal static void AppendContributors(
        List<Node> target,
        IReadOnlyList<SettingsSchema> contributors,
        SettingsSectionId section)
    {
        foreach (var schema in contributors.Where(c => c.Section == section))
        {
            var rows = new List<Node>();
            if (schema.SecretSlots is { Count: > 0 })
            {
                foreach (var slot in schema.SecretSlots)
                {
                    var brandAsset = ResolveBrandAsset(slot.ProviderHint);
                    rows.Add(new SettingRow(
                        Key: $"row:slot:{slot.SecretName}",
                        Title: slot.DisplayLabel,
                        Description: slot.Description,
                        Icon: schema.Icon,
                        Control: Layout.HStack(
                            Space.Xs,
                            brandAsset is not null ? new BrandIcon($"brand:{slot.ProviderHint}", brandAsset, Size: 20) : null,
                            new Button(
                                $"btn:configure-slot:{slot.SecretName}",
                                "Configure",
                                Intent: new Intent(IntentKind.OpenWindow, "vault-prompt"),
                                Variant: ButtonVariant.Secondary,
                                Icon: "key-round")
                                .WithSize(ControlSize.Sm))));
                }
            }

            foreach (var field in schema.Fields)
            {
                rows.Add(new SettingRow(
                    Key: $"row:contrib:{schema.Owner.FullName}:{field.Key}",
                    Title: field.Label,
                    Description: field.Description ?? $"Contributed by {schema.SectionTitle}",
                    Icon: schema.Icon,
                    Control: new Badge(field.Secret ? "PIN-Vault" : "Managed", "neutral")));
            }

            if (rows.Count > 0)
            {
                target.Add(Layout.Panel(
                    key: $"panel:contrib:{schema.Owner.FullName}",
                    title: schema.SectionTitle,
                    child: Layout.VStack(Space.Sm, [.. rows])));
            }
        }
    }

    private static string? ResolveBrandAsset(string? hint) => (hint ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "1password" => "assets/icons/brands/1password.png",
        "vaultwarden" => "assets/icons/brands/vaultwarden.png",
        "github" => "assets/icons/brands/github.png",
        "linear" => "assets/icons/brands/linear.png",
        "google" or "gmail" => "assets/icons/brands/google.png",
        "openai" => "assets/icons/brands/openai.png",
        "anthropic" => "assets/icons/brands/anthropic.png",
        "openrouter" => "assets/icons/brands/openrouter.png",
        _ => null,
    };
}
