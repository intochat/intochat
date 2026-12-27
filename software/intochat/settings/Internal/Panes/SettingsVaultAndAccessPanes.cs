using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;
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
            secretRows.Add(Ui.SettingRow(
                key: $"row:secret:{entry.Name}",
                title: $"{entry.Label} ({entry.MaskedTail})",
                description: $"Key: {entry.Name} · Revision #{entry.Revision} · Encrypted in PIN-Vault",
                icon: "key-round",
                control: Ui.HStack(
                    Space.Xs,
                    Ui.Button(
                        key: $"btn:rotate-secret:{entry.Name}",
                        label: "Rotate",
                        signal: new RotateVaultSecretSignal(entry.Name),
                        variant: ButtonVariant.Secondary,
                        icon: "rotate-cw",
                        small: true),
                    Ui.Button(
                        key: $"btn:remove-secret:{entry.Name}",
                        label: "Remove",
                        signal: new RemoveVaultSecretSignal(entry.Name),
                        variant: ButtonVariant.Ghost,
                        icon: "trash-2",
                        small: true))));
        }

        if (secretRows.Count == 0)
        {
            secretRows.Add(Ui.SettingRow(
                key: "row:vault-default-hint",
                title: "PIN-Vault Custody Active",
                description: "Click + Add Secret to store API keys in an isolated capture-guarded SecureWindow.",
                icon: "shield-check",
                control: Ui.Badge("Encrypted", "accent")));
        }

        var children = new List<Node>
        {
            Ui.HStack(
                Space.Sm,
                Ui.Heading("API Keys & Vault", 2, "Encrypted PIN-Vault secrets (+ Add Secret opens isolated SecureWindow)."),
                Ui.Button(
                    key: "btn:add-secret",
                    label: "+ Add Secret",
                    intent: new Intent(IntentKind.OpenWindow, "vault-prompt"),
                    variant: ButtonVariant.Primary,
                    icon: "plus",
                    small: true)),
            Ui.Panel(
                key: "panel:vault-secrets",
                title: "Stored PIN-Vault Keys (Masked)",
                child: Ui.VStack(Space.Sm, [.. secretRows])),
        };

        AppendContributors(children, contributors, SettingsSectionId.Vault);

        if (!string.IsNullOrWhiteSpace(s.StatusMessage))
        {
            children.Add(Ui.StatusPill(s.LastActionOk ? StatusKind.Done : StatusKind.Error, s.StatusMessage));
        }

        return Ui.VStack(Space.Lg, [.. children]);
    }

    public static Node RenderApps(SettingsShellState s, IReadOnlyList<SettingsSchema> contributors)
    {
        var children = new List<Node>
        {
            Ui.Heading("Apps & Access", 2, "Per-app narrowed permissions and shared Assistant memory."),
            Ui.Panel(
                key: "panel:apps-access",
                title: "App Custody & Permissions",
                child: Ui.VStack(
                    Space.Sm,
                    Ui.SettingRow(
                        key: "row:narrowed-permissions",
                        title: "Narrowed Per-App Permissions",
                        description: "Each software package only accesses the folders and tools you explicitly approve.",
                        control: Ui.Toggle("toggle:narrowed-permissions", "Enabled", s.NarrowedPerAppPermissions, new ToggleSettingFlagSignal("apps.narrowed", !s.NarrowedPerAppPermissions))),
                    Ui.SettingRow(
                        key: "row:shared-memory",
                        title: "Shared Assistant Memory Across Apps",
                        description: "Allows Notes, Tasks, and Chat to reference verified episodic memory.",
                        control: Ui.Toggle("toggle:shared-memory", "Enabled", s.SharedAssistantMemory, new ToggleSettingFlagSignal("apps.shared-memory", !s.SharedAssistantMemory))),
                    Ui.SettingRow(
                        key: "row:ask-destructive",
                        title: "Ask Before Destructive Tool Actions",
                        description: "Requires 1-click approval before deleting files or pushing git commits.",
                        control: Ui.Toggle("toggle:ask-destructive", "Enabled", s.AskBeforeDestructive, new ToggleSettingFlagSignal("apps.ask-destructive", !s.AskBeforeDestructive))))),
        };
        AppendContributors(children, contributors, SettingsSectionId.Apps);
        return Ui.VStack(Space.Lg, [.. children]);
    }

    public static Node RenderArtCraft(SettingsShellState s, IReadOnlyList<SettingsSchema> contributors)
    {
        var children = new List<Node>
        {
            Ui.Heading("ArtCraft Studios", 2, "Direct Ctrl+S disk save, Author/Theme sync, and Local/Mesh collaboration."),
            Ui.Panel(
                key: "panel:artcraft-settings",
                title: "Managed Host Bridge",
                child: Ui.VStack(
                    Space.Sm,
                    Ui.SettingRow(
                        key: "row:artcraft-direct-save",
                        title: "Direct Disk Save on Ctrl+S (Managed Host Mode)",
                        description: "Writes atomically straight back to the opened file with zero browser Downloads.",
                        control: Ui.Toggle("toggle:artcraft-direct-save", "Enabled", s.ArtCraftDirectDiskSave, new ToggleSettingFlagSignal("artcraft.direct-save", !s.ArtCraftDirectDiskSave))),
                    Ui.SettingRow(
                        key: "row:artcraft-sync-theme",
                        title: "Sync Owner Name & OS Theme",
                        description: "Pre-fills your name and syncs Light/Dark/Reduce Motion to all 18 studios.",
                        control: Ui.Toggle("toggle:artcraft-sync-theme", "Enabled", s.ArtCraftSyncTheme, new ToggleSettingFlagSignal("artcraft.sync-theme", !s.ArtCraftSyncTheme))),
                    Ui.SettingRow(
                        key: "row:artcraft-mesh-collab",
                        title: "Local / Mesh Collaboration Server",
                        description: "Uses local loopback WebSocket instead of external cloud relay.",
                        control: Ui.Toggle("toggle:artcraft-mesh-collab", "Enabled", s.ArtCraftMeshCollab, new ToggleSettingFlagSignal("artcraft.mesh-collab", !s.ArtCraftMeshCollab))),
                    Ui.SettingRow(
                        key: "row:artcraft-file-assoc",
                        title: "Default File Associations (.xlsx -> GridCraft, .figcraft -> FigCraft)",
                        description: "Opens files natively in their paired ArtCraft studio.",
                        control: Ui.Toggle("toggle:artcraft-file-assoc", "Enabled", s.ArtCraftFileAssociations, new ToggleSettingFlagSignal("artcraft.file-assoc", !s.ArtCraftFileAssociations))))),
        };
        AppendContributors(children, contributors, SettingsSectionId.ArtCraft);
        return Ui.VStack(Space.Lg, [.. children]);
    }

    public static Node RenderFiles(SettingsShellState s, IReadOnlyList<SettingsSchema> contributors)
    {
        var children = new List<Node>
        {
            Ui.Heading("Files & Custody", 2, "Leased local folders and mounted Cloud / Google Drives."),
            Ui.Panel(
                key: "panel:files-custody",
                title: "Storage Mounts",
                child: Ui.VStack(
                    Space.Sm,
                    Ui.SettingRow(
                        key: "row:lease-downloads",
                        title: "Lease Local Downloads Folder",
                        description: "Grants Assistant read/open access for GridCraft and Files Explorer.",
                        control: Ui.Toggle("toggle:lease-downloads", "Leased", s.LeaseDownloadsFolder, new ToggleSettingFlagSignal("files.lease-downloads", !s.LeaseDownloadsFolder))),
                    Ui.SettingRow(
                        key: "row:mount-gdrive",
                        title: "Mount Google Drive Read/Write",
                        description: "Shows Drive files alongside local PC files with Source badges.",
                        control: Ui.Toggle("toggle:mount-gdrive", "Mounted", s.MountGoogleDrive, new ToggleSettingFlagSignal("files.mount-gdrive", !s.MountGoogleDrive))))),
        };
        AppendContributors(children, contributors, SettingsSectionId.Files);
        return Ui.VStack(Space.Lg, [.. children]);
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
                    rows.Add(Ui.SettingRow(
                        key: $"row:slot:{slot.SecretName}",
                        title: slot.DisplayLabel,
                        description: slot.Description,
                        icon: schema.Icon,
                        control: Ui.HStack(
                            Space.Xs,
                            brandAsset is not null ? Ui.BrandIcon($"brand:{slot.ProviderHint}", brandAsset, size: 20) : null,
                            Ui.Button(
                                key: $"btn:configure-slot:{slot.SecretName}",
                                label: "Configure",
                                intent: new Intent(IntentKind.OpenWindow, "vault-prompt"),
                                variant: ButtonVariant.Secondary,
                                icon: "key-round",
                                small: true))));
                }
            }

            foreach (var field in schema.Fields)
            {
                rows.Add(Ui.SettingRow(
                    key: $"row:contrib:{schema.Owner.FullName}:{field.Key}",
                    title: field.Label,
                    description: field.Description ?? $"Contributed by {schema.SectionTitle}",
                    icon: schema.Icon,
                    control: Ui.Badge(field.Secret ? "PIN-Vault" : "Managed", "neutral")));
            }

            if (rows.Count > 0)
            {
                target.Add(Ui.Panel(
                    key: $"panel:contrib:{schema.Owner.FullName}",
                    title: schema.SectionTitle,
                    child: Ui.VStack(Space.Sm, [.. rows])));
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
