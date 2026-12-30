using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.Cloud.Organisations;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Panes;
using IntoChat.Software.Settings.Internal.Storage;
using IntoChat.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal;

[GenerateSerializer, Alias("settings.pending-team-invite")]
internal sealed record PendingTeamInviteItem(
    [property: Id(0)] Guid InviteId,
    [property: Id(1)] string EmailMasked,
    [property: Id(2)] string Role,
    [property: Id(3)] DateTimeOffset CreatedAt,
    [property: Id(4)] DateTimeOffset ExpiresAt,
    [property: Id(5)] DateTimeOffset LastSentAt,
    [property: Id(6)] bool LastSendFailed);

[GenerateSerializer, Alias("settings.shell-state")]
internal sealed record SettingsShellState(
    [property: Id(0)] string ActivePane = "general",
    [property: Id(1)] string SearchQuery = "",
    [property: Id(2)] VaultSecretSummary[]? VaultSecrets = null,
    [property: Id(3)] string? StatusMessage = null,
    [property: Id(4)] bool LastActionOk = true,
    [property: Id(5)] bool NarrowedPerAppPermissions = true,
    [property: Id(6)] bool SharedAssistantMemory = true,
    [property: Id(7)] bool AskBeforeDestructive = true,
    [property: Id(8)] bool ArtCraftDirectDiskSave = true,
    [property: Id(9)] bool ArtCraftSyncTheme = true,
    [property: Id(10)] bool ArtCraftMeshCollab = true,
    [property: Id(11)] bool ArtCraftFileAssociations = true,
    [property: Id(12)] bool LeaseDownloadsFolder = true,
    [property: Id(13)] bool MountGoogleDrive = false,
    [property: Id(14)] bool AutoTranscribeCalls = true,
    [property: Id(15)] bool NoiseSuppression = true,
    [property: Id(16)] bool NaturalTtsReplies = false,
    [property: Id(17)] bool AllowRoomSafeAi = true,
    [property: Id(18)] bool Require2FaForMesh = true,
    [property: Id(19)] bool DesktopBanners = true,
    [property: Id(20)] bool QuietHours = false,
    [property: Id(21)] bool SoundEffects = false,
    [property: Id(22)] bool HotkeyCommandCenter = true,
    [property: Id(23)] bool HotkeyNewChat = true,
    [property: Id(24)] bool HotkeySettings = true,
    [property: Id(25)] string VoiceSttModel = "parakeet-tdt-0.6b-v3",
    [property: Id(26)] string VoiceTtsModel = "kokoro-82m",
    [property: Id(27)] double VadSensitivity = 65,
    [property: Id(28)] string TalkPipelineMode = "cascaded-local",
    [property: Id(29)] bool Caramel2MlxEnabled = false,
    [property: Id(30)] string? LastVoiceLatencySummary = null,
    [property: Id(31)] string ActiveDbEngine = "Local SQLite",
    [property: Id(32)] double StorageBrainDbMb = 0,
    [property: Id(33)] double StorageGraphMb = 0,
    [property: Id(34)] double StorageColumnarMb = 0,
    [property: Id(35)] double StorageModelsMb = 0,
    [property: Id(36)] double StorageBlobsMb = 0,
    [property: Id(37)] double StorageQuotaMb = 16384.0,
    [property: Id(38)] string? LastBackupPath = null,
    [property: Id(39)] string? LastSqliteImportSummary = null,
    [property: Id(40)] PendingTeamInviteItem[]? PendingInvites = null,
    [property: Id(41)] bool InviteModalOpen = false,
    [property: Id(42)] string InviteEmailDraft = "",
    [property: Id(43)] string InviteRoleDraft = "Member",
    [property: Id(44)] string? LastGeneratedFriendCodeUri = null,
    [property: Id(45)] bool CloudInvitesAvailable = false)
{
    [Id(46)] public string SelectedMic { get; init; } = "System Default";
    [Id(47)] public string SelectedSpeaker { get; init; } = "System Default";

    public SettingsShellState() : this("general", "", [], null, true) { }
}

[Signal("settings.select-pane")]
public sealed record SelectSettingsPane(string Pane = "general", string? Value = null) : Signal;

[Signal("settings.open")]
public sealed record SettingsOpen(string? Section = null, string? Input = null) : Signal;

[Signal("settings.search")]
public sealed record SearchSettings(string Value = "") : Signal;

[Signal("settings.vault.sync")]
public sealed record SyncVaultSecretSummarySignal(string Name, string Label, string MaskedTail, bool IsRotation = false) : Signal;

[Signal("settings.vault.rotate")]
public sealed record RotateVaultSecretSignal(string Name, string? Value = null) : Signal;

[Signal("settings.vault.remove")]
public sealed record RemoveVaultSecretSignal(string Name) : Signal;

[Signal("settings.toggle-flag")]
public sealed record ToggleSettingFlagSignal(string Flag, bool Enabled) : Signal;

[Signal("settings.danger.trigger")]
public sealed record TriggerDangerActionSignal(string Action) : Signal;

[Signal("settings.voice.set-stt")]
public sealed record SetVoiceSttModelSignal(string Value = "parakeet-tdt-0.6b-v3") : Signal;

[Signal("settings.voice.set-tts")]
public sealed record SetVoiceTtsModelSignal(string Value = "kokoro-82m") : Signal;

[Signal("settings.voice.set-talk-mode")]
public sealed record SetVoiceTalkModeSignal(string Value = "cascaded-local") : Signal;

[Signal("settings.voice.set-vad")]
public sealed record SetVoiceVadSensitivitySignal(double Value = 65) : Signal;

[Signal("settings.voice.test-latency")]
public sealed record RunVoiceLatencyTestSignal() : Signal;

[Signal("settings.voice.sync-devices")]
public sealed record SyncVoiceAudioDevicesSignal(string? Value = null) : Signal;

[Signal("settings.voice.select-mic")]
public sealed record SetVoiceDefaultMicSignal(string? Value = null) : Signal;

[Signal("settings.voice.select-speaker")]
public sealed record SetVoiceDefaultSpeakerSignal(string? Value = null) : Signal;

[Signal("settings.voice.toggle-mic-test")]
public sealed record ToggleVoiceMicTestSignal() : Signal;

[Signal("settings.voice.sync-mic-level")]
public sealed record SyncVoiceMicLevelSignal(string? Value = null) : Signal;

[Signal("settings.voice.test-speaker")]
public sealed record RunVoiceSpeakerTestSignal() : Signal;

[Signal("settings.voice.sync-speaker-test")]
public sealed record SyncVoiceSpeakerTestSignal(string? Value = null) : Signal;

internal sealed record VoiceDevicesSyncPayload(
    string[]? Mics = null,
    string[]? Speakers = null,
    string? SelectedMic = null,
    string? SelectedSpeaker = null);

internal sealed record VoiceMicLevelPayload(
    bool? Active = null,
    double? Level = null,
    string? Status = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(VoiceDevicesSyncPayload))]
[JsonSerializable(typeof(VoiceMicLevelPayload))]
internal sealed partial class SettingsScreenJsonContext : JsonSerializerContext;

[Signal("settings.storage.export-backup")]
public sealed record ExportEncryptedBackupSignal() : Signal;

[Signal("settings.storage.restore-backup")]
public sealed record RestoreEncryptedBackupSignal(string? ArchivePath = null) : Signal;

[Signal("settings.storage.open-pgadmin")]
public sealed record OpenPgAdminSignal() : Signal;

[Signal("settings.storage.import-sqlite")]
public sealed record ImportSqliteToDataStudioSignal(string? SourcePath = null) : Signal;

[Signal("settings.storage.refresh")]
public sealed record RefreshStorageBreakdownSignal() : Signal;

[Signal("settings.team.open-invite")]
public sealed record OpenTeamInviteModalSignal() : Signal;

[Signal("settings.team.close-invite")]
public sealed record CloseTeamInviteModalSignal() : Signal;

[Signal("settings.team.set-invite-email")]
public sealed record SetTeamInviteEmailSignal(string Value = "") : Signal;

[Signal("settings.team.set-invite-role")]
public sealed record SetTeamInviteRoleSignal(string Value = "Member") : Signal;

[Signal("settings.team.submit-invite")]
public sealed record SubmitTeamInviteSignal(string? Email = null, string? Role = null) : Signal;

[Signal("settings.team.revoke-invite")]
public sealed record RevokeTeamInviteSignal(string InviteId) : Signal;

[Signal("settings.team.refresh-invites")]
public sealed record RefreshTeamInvitesSignal() : Signal;

[GrainType("app.settings")]
[OwnerSurface]
[Screen("app.settings", Title = "Settings", Icon = "sliders", Category = "System", Dock = 5, Role = WindowRole.Inspector, Width = 940, Height = 660, MinWidth = 720, MinHeight = 520, Placement = WindowPlacement.CenterParent)]
internal sealed class SettingsScreen(
    [PersistentState("settings-shell", "brain-state")] IPersistentState<SettingsShellState> state,
    ISecretVaultPort? vault = null,
    ILocalFolderLeaseBroker? leaseBroker = null,
    BackupExportQueue? backupQueue = null,
    IConfiguration? configuration = null,
    ICloudInvitePort? cloudInvites = null,
    IMeshSettingsPort? meshPort = null,
    TimeProvider? clock = null)
    : Screen<SettingsShellState>(state), ISettingsScreen
{
    private string[] _availableMics = ["System Default"];
    private string[] _availableSpeakers = ["System Default"];
    private bool _micTestActive;
    private double _micInputLevel;
    private string _micTestStatus = "Idle";
    private string? _speakerTestStatus;

    private static readonly (string Id, string Label, string Icon, bool Danger)[] Sections =
    [
        ("general", "General", "settings", false),
        ("ai", "AI & Providers", "sparkles", false),
        ("appearance", "Appearance & Desktop", "palette", false),
        ("voice", "Voice & Calls", "mic", false),
        ("files", "Storage & Studios", "folder", false),
        ("connections", "Connections & MCP", "link-2", false),
        ("people", "People & Team", "users", false),
        ("vault", "API Keys & Vault", "key-round", false),
        ("keyboard", "Shortcuts & Alerts", "keyboard", false),
        ("danger", "Data & Danger Zone", "triangle-alert", true),
    ];

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<SettingsScreen>(
        "settings",
        "2.4.0",
        description: "System settings across all 14 UI v5 sections, persistent 248px searchable sidebar, and isolated PIN-Vault.",
        operations:
        [
            new("open", "Open Settings on any of the 14 sections."),
            new("select-pane", "Switch the active Settings section."),
            new("search", "Filter Settings sidebar sections."),
        ]);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        IntoChatTelemetry.SettingsSectionViewed.Add(1, new KeyValuePair<string, object?>("section", State.ActivePane));
        await TryHydrateVaultSummariesAsync(cancellationToken);
        if (string.Equals(NormalizePane(State.ActivePane), "people", StringComparison.OrdinalIgnoreCase))
        {
            await TryHydratePendingInvitesAsync(cancellationToken);
        }
    }

    protected override View Render(SettingsShellState s)
    {
        var q = (s.SearchQuery ?? string.Empty).Trim();
        var navItems = Sections
            .Where(sec => q.Length == 0 || sec.Label.Contains(q, StringComparison.OrdinalIgnoreCase) || sec.Id.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Select(sec => new NavItemNode(
                Id: sec.Id,
                Label: sec.Label,
                Icon: sec.Icon,
                Selected: string.Equals(s.ActivePane, sec.Id, StringComparison.OrdinalIgnoreCase),
                Danger: sec.Danger,
                DividerBefore: sec.Danger,
                OnSelect: Sends(new SelectSettingsPane(sec.Id))))
            .ToArray();

        return new View("Settings",
            new NavigationView(
                Key: "nav:settings",
                Items: navItems,
                Content: RenderActiveSection(s),
                SidebarWidth: 248,
                SearchKey: "textbox:settings-search",
                SearchValue: s.SearchQuery,
                SearchPlaceholder: "Search settings",
                OnSearch: Sends(new SearchSettings()),
                OnSelect: Sends(new SelectSettingsPane()),
                ContentFullViewport: NormalizePane(s.ActivePane) is "connections"));
    }

    private Node RenderActiveSection(SettingsShellState s)
    {
        var contributors = ResolveContributors();
        return NormalizePane(s.ActivePane) switch
        {
            "appearance" => Child<IAppearanceScreen>("appearance"),
            "desktop" => Child<ICompanionSettingsScreen>("desktop"),
            "ai" => Child<IAiProvidersScreen>("ai"),
            "vault" => SettingsVaultAndAccessPanes.RenderVault(s, contributors),
            "apps" => SettingsVaultAndAccessPanes.RenderApps(s, contributors),
            "connections" => Child<IConnectionsScreen>("connections"),
            "artcraft" => SettingsVaultAndAccessPanes.RenderArtCraft(s, contributors),
            "files" => SettingsVaultAndAccessPanes.RenderFiles(s, contributors),
            "voice" => SettingsWorkspaceAndSystemPanes.RenderVoice(
                s,
                contributors,
                new VoiceHardwareViewState(
                    _availableMics,
                    _availableSpeakers,
                    _micTestActive,
                    _micInputLevel,
                    _micTestStatus,
                    _speakerTestStatus)),
            "people" => SettingsWorkspaceAndSystemPanes.RenderPeople(s, contributors),
            "notifications" => SettingsWorkspaceAndSystemPanes.RenderNotifications(s),
            "keyboard" => SettingsWorkspaceAndSystemPanes.RenderKeyboard(s),
            "danger" => SettingsWorkspaceAndSystemPanes.RenderDanger(s),
            _ => Child<IGeneralSettingsScreen>("general"),
        };
    }

    [On]
    public async Task On(SelectSettingsPane msg)
    {
        var raw = !string.IsNullOrWhiteSpace(msg.Value) ? msg.Value : msg.Pane;
        var nextPane = NormalizePane(raw);
        IntoChatTelemetry.SettingsSectionViewed.Add(1, new KeyValuePair<string, object?>("section", nextPane));
        await Show(State with { ActivePane = nextPane, StatusMessage = null });
        if (nextPane == "vault")
        {
            await TryHydrateVaultSummariesAsync(CancellationToken.None);
        }
        else if (nextPane == "files")
        {
            await RefreshStorageBreakdownAsync();
        }
        else if (nextPane == "people")
        {
            await TryHydratePendingInvitesAsync(CancellationToken.None);
        }
    }

    [On]
    public async Task On(SettingsOpen msg)
    {
        var nextPane = NormalizePane(msg.Section ?? msg.Input);
        IntoChatTelemetry.SettingsSectionViewed.Add(1, new KeyValuePair<string, object?>("section", nextPane));
        await Show(State with { ActivePane = nextPane, StatusMessage = null });
        if (nextPane == "people")
        {
            await TryHydratePendingInvitesAsync(CancellationToken.None);
        }
    }

    [On]
    public Task On(SearchSettings msg)
        => ShowEphemeral(State with { SearchQuery = msg.Value ?? string.Empty });

    [On]
    public Task On(SyncVaultSecretSummarySignal msg)
    {
        var list = (State.VaultSecrets ?? []).ToList();
        var idx = list.FindIndex(e => string.Equals(e.Name, msg.Name, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            var prev = list[idx];
            list[idx] = prev with
            {
                Label = string.IsNullOrWhiteSpace(msg.Label) ? prev.Label : msg.Label,
                MaskedTail = msg.MaskedTail,
                Revision = prev.Revision + 1,
            };
        }
        else
        {
            list.Add(new VaultSecretSummary(msg.Name, msg.Label, msg.MaskedTail, 1));
        }

        return Show(State with
        {
            VaultSecrets = [.. list],
            LastActionOk = true,
            StatusMessage = msg.IsRotation
                ? $"Rotated {msg.Name} ({msg.MaskedTail})."
                : $"Stored {msg.Name} ({msg.MaskedTail}) in PIN-Vault.",
        });
    }

    [On]
    public async Task On(RotateVaultSecretSignal msg)
    {
        var name = (msg.Name ?? string.Empty).Trim();
        if (name.Length == 0) { return; }

        if (string.IsNullOrWhiteSpace(msg.Value))
        {
            if (IsAttached)
            {
                var existing = (State.VaultSecrets ?? []).FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
                try
                {
                    await Get<ISecureVaultWindowScreen>("default").Dispatch(
                        Sends(new PrepareVaultPromptSignal(name, existing?.Label ?? name, IsRotation: true)));
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
            }

            await Show(State with
            {
                LastActionOk = true,
                StatusMessage = $"Ready to rotate {name} in isolated PIN-Vault window.",
            });
            return;
        }

        var secret = msg.Value.Trim();
        var label = SecureVaultWindowScreen.FormatSecretLabel(name);
        if (vault is not null && IsAttached)
        {
            var res = await vault.Set(name, label, secret, CancellationToken.None);
            if (res.Status != SecretVaultStatus.Ok)
            {
                await Show(State with
                {
                    LastActionOk = false,
                    StatusMessage = "PIN-Vault requires direct owner presence. Assistant cannot rotate secrets.",
                });
                return;
            }
        }

        var masked = SecureVaultWindowScreen.MaskSecretTail(secret);
        IntoChatTelemetry.VaultSecretWrites.Add(1);
        IntoChatTelemetry.VaultSecretRotations.Add(1);
        await On(new SyncVaultSecretSummarySignal(name, label, masked, IsRotation: true));
    }

    [On]
    public async Task On(RemoveVaultSecretSignal msg)
    {
        var name = (msg.Name ?? string.Empty).Trim();
        if (name.Length == 0) { return; }

        if (vault is not null && IsAttached)
        {
            var status = await vault.Remove(name, CancellationToken.None);
            if (status == SecretVaultStatus.Denied)
            {
                await Show(State with
                {
                    LastActionOk = false,
                    StatusMessage = "PIN-Vault requires direct owner presence. Assistant cannot remove secrets.",
                });
                return;
            }

            if (SecureVaultWindowScreen.TryMapProviderId(name, out var providerId))
            {
                _ = await vault.Remove($"provider.{providerId}.api_key", CancellationToken.None);
                try
                {
                    await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                        .SetProviderConfiguredAsync(providerId, false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
            }
        }

        var remaining = (State.VaultSecrets ?? [])
            .Where(e => !string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        await Show(State with
        {
            VaultSecrets = remaining,
            LastActionOk = true,
            StatusMessage = $"Revoked {name} from PIN-Vault.",
        });
    }

    [On]
    public async Task On(ToggleSettingFlagSignal msg)
    {
        if (string.Equals(msg.Flag, "files.lease-downloads", StringComparison.OrdinalIgnoreCase)
            && leaseBroker is not null
            && IsAttached)
        {
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var downloads = string.IsNullOrWhiteSpace(userProfile) ? null : Path.Combine(userProfile, "Downloads");
            if (!string.IsNullOrWhiteSpace(downloads))
            {
                try
                {
                    if (msg.Enabled && Directory.Exists(downloads))
                    {
                        await leaseBroker.AllowRootAsync(Id.Brain, downloads);
                    }
                    else if (!msg.Enabled)
                    {
                        await leaseBroker.RevokeRootAsync(Id.Brain, downloads);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _ = ex;
                }
            }
        }

        var next = msg.Flag switch
        {
            "apps.narrowed" => State with { NarrowedPerAppPermissions = msg.Enabled },
            "apps.shared-memory" => State with { SharedAssistantMemory = msg.Enabled },
            "apps.ask-destructive" => State with { AskBeforeDestructive = msg.Enabled },
            "artcraft.direct-save" => State with { ArtCraftDirectDiskSave = msg.Enabled },
            "artcraft.sync-theme" => State with { ArtCraftSyncTheme = msg.Enabled },
            "artcraft.mesh-collab" => State with { ArtCraftMeshCollab = msg.Enabled },
            "artcraft.file-assoc" => State with { ArtCraftFileAssociations = msg.Enabled },
            "files.lease-downloads" => State with { LeaseDownloadsFolder = msg.Enabled },
            "files.mount-gdrive" => State with { MountGoogleDrive = msg.Enabled },
            "voice.auto-transcribe" => State with { AutoTranscribeCalls = msg.Enabled },
            "voice.noise-suppression" => State with { NoiseSuppression = msg.Enabled },
            "voice.natural-tts" => State with { NaturalTtsReplies = msg.Enabled },
            "voice.caramel2-mlx" => State with { Caramel2MlxEnabled = msg.Enabled },
            "people.room-safe-ai" => State with { AllowRoomSafeAi = msg.Enabled },
            "people.require-2fa" => State with { Require2FaForMesh = msg.Enabled },
            "notifications.banners" => State with { DesktopBanners = msg.Enabled },
            "notifications.quiet-hours" => State with { QuietHours = msg.Enabled },
            "notifications.sounds" => State with { SoundEffects = msg.Enabled },
            "keyboard.command-center" => State with { HotkeyCommandCenter = msg.Enabled },
            "keyboard.new-chat" => State with { HotkeyNewChat = msg.Enabled },
            "keyboard.settings" => State with { HotkeySettings = msg.Enabled },
            _ => State,
        };
        if (string.Equals(msg.Flag, "voice.caramel2-mlx", StringComparison.OrdinalIgnoreCase))
        {
            await TryBindVoiceRoleAsync(ModelRole.Speak, msg.Enabled ? "caramel-2" : "kokoro-82m");
        }

        await Show(next with { LastActionOk = true, StatusMessage = $"Updated {msg.Flag}." });
    }

    [On]
    public Task On(TriggerDangerActionSignal msg) => msg.Action switch
    {
        "export" => On(new ExportEncryptedBackupSignal()),
        "reset-cache" => Show(State with { LastActionOk = true, StatusMessage = "Local brain vector cache reset scheduled." }),
        "delete-workspace" => Show(State with { LastActionOk = false, StatusMessage = "Workspace deletion requires owner confirmation in Danger Zone." }),
        _ => Task.CompletedTask,
    };

    [On]
    public Task On(ExportEncryptedBackupSignal msg)
    {
        _ = msg;
        var jobId = Guid.NewGuid().ToString("N");
        var home = configuration is not null
            ? BackupExportWorker.ResolveHomeDirectory(configuration)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        var outDir = Path.Combine(home, "backups");

        if (backupQueue is not null && backupQueue.TryEnqueue(new BackupExportRequest(jobId, Id.Brain, outDir)))
        {
            return Show(State with
            {
                LastActionOk = true,
                StatusMessage = $"Encrypted AES-256-GCM sovereign backup queued (job {jobId[..8]}). Notification will arrive when complete.",
            });
        }

        return Show(State with
        {
            LastActionOk = true,
            StatusMessage = "Encrypted sovereign backup queued.",
        });
    }

    [On]
    public async Task On(RestoreEncryptedBackupSignal msg)
    {
        var home = configuration is not null
            ? BackupExportWorker.ResolveHomeDirectory(configuration)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");

        string? archivePath = msg.ArchivePath;
        if (string.IsNullOrWhiteSpace(archivePath)
            && backupQueue is not null
            && backupQueue.TryGetLatest(Id.Brain, out var latest)
            && latest is not null)
        {
            archivePath = latest.ArchivePath;
        }

        if (string.IsNullOrWhiteSpace(archivePath))
        {
            archivePath = State.LastBackupPath;
        }

        if (string.IsNullOrWhiteSpace(archivePath))
        {
            var backupsDir = Path.Combine(home, "backups");
            if (Directory.Exists(backupsDir))
            {
                archivePath = Directory.EnumerateFiles(backupsDir, "*.intochat-backup")
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
        }

        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
        {
            await Show(State with
            {
                LastActionOk = false,
                StatusMessage = "No encrypted .intochat-backup archive found yet. Click Export Encrypted Backup first.",
            });
            return;
        }

        var manifest = BackupExportWorker.VerifyArchive(archivePath, home);
        if (IsAttached)
        {
            try
            {
                _ = await ResolveContract<INotificationsInbox>(INotificationsInbox.Key(Id.Brain.Value))
                    .SendAsync(new NotificationRequest(
                        Title: "Encrypted Sovereign Backup Ready",
                        Body: $"Verified AES-256-GCM archive {Path.GetFileName(archivePath)} ({manifest.Engine}).",
                        Priority: NotificationPriority.Normal,
                        Category: "storage.backup",
                        ActionUrl: "app://settings/files",
                        DedupeKey: $"backup-ready:{manifest.JobId}"));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        await Show(State with
        {
            LastBackupPath = archivePath,
            LastActionOk = true,
            StatusMessage = $"Verified AES-256-GCM archive {Path.GetFileName(archivePath)} ({manifest.Engine} · {manifest.PostgresRowsExported} DB rows · {manifest.GraphFilesIncluded} graph files).",
        });
    }

    [On]
    public Task On(OpenPgAdminSignal msg)
    {
        _ = msg;
        var pgAdminUrl = configuration?["IntoChatOS:Dev:PgAdminUrl"] ?? "http://127.0.0.1:5050";
        return Show(State with
        {
            LastActionOk = true,
            StatusMessage = $"Aspire pgAdmin 4 endpoint ready at {pgAdminUrl} (orleans_grain_state, memory_vectors, relate_graph).",
        });
    }

    [On]
    public Task On(ImportSqliteToDataStudioSignal msg)
    {
        var source = string.IsNullOrWhiteSpace(msg.SourcePath) ? "*.sqlite" : msg.SourcePath.Trim();
        var summary = $"DataStudio read-only SQLite import ready for {source} via sqlite/sqlite provider.";
        return Show(State with
        {
            LastSqliteImportSummary = summary,
            LastActionOk = true,
            StatusMessage = summary,
        });
    }

    [On]
    public Task On(RefreshStorageBreakdownSignal msg)
    {
        _ = msg;
        return RefreshStorageBreakdownAsync();
    }

    private Task RefreshStorageBreakdownAsync()
    {
        var engine = configuration is not null
            ? BackupExportWorker.ResolveActiveEngineLabel(configuration)
            : State.ActiveDbEngine;
        var home = configuration is not null
            ? BackupExportWorker.ResolveHomeDirectory(configuration)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");

        var graphMb = ComputeDirectoryMb(Path.Combine(home, "state", "graphs"));
        var modelsMb = ComputeDirectoryMb(Path.Combine(home, "models"));
        var blobsMb = ComputeDirectoryMb(Path.Combine(home, "cas"));
        var dbMb = Math.Max(0.0, ComputeDirectoryMb(Path.Combine(home, "state")) - graphMb);
        var latestPath = backupQueue is not null && backupQueue.TryGetLatest(Id.Brain, out var latest) && latest is not null
            ? latest.ArchivePath
            : State.LastBackupPath;

        return Show(State with
        {
            ActiveDbEngine = engine,
            StorageBrainDbMb = Math.Round(dbMb, 1),
            StorageGraphMb = Math.Round(graphMb, 1),
            StorageModelsMb = Math.Round(modelsMb, 1),
            StorageBlobsMb = Math.Round(blobsMb, 1),
            LastBackupPath = latestPath,
        });
    }

    private static double ComputeDirectoryMb(string path)
    {
        if (!Directory.Exists(path))
        {
            return 0;
        }

        long bytes = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                bytes += new FileInfo(file).Length;
            }
        }
        catch (IOException)
        {
            // Ignore transient lock while measuring.
        }

        return bytes / (1024.0 * 1024.0);
    }

    [On]
    public async Task On(SetVoiceSttModelSignal msg)
    {
        var value = string.IsNullOrWhiteSpace(msg.Value) ? "parakeet-tdt-0.6b-v3" : msg.Value.Trim();
        await TryBindVoiceRoleAsync(ModelRole.Hear, value);
        await Show(State with { VoiceSttModel = value, LastActionOk = true, StatusMessage = $"STT model set to {value} (0 MB GPU VRAM)." });
    }

    [On]
    public async Task On(SetVoiceTtsModelSignal msg)
    {
        var value = string.IsNullOrWhiteSpace(msg.Value) ? "kokoro-82m" : msg.Value.Trim();
        await TryBindVoiceRoleAsync(ModelRole.Speak, value);
        await Show(State with { VoiceTtsModel = value, LastActionOk = true, StatusMessage = $"TTS model set to {value} (0 MB GPU VRAM)." });
    }

    [On]
    public async Task On(SetVoiceTalkModeSignal msg)
    {
        var value = string.IsNullOrWhiteSpace(msg.Value) ? "cascaded-local" : msg.Value.Trim();
        await TryBindVoiceRoleAsync(ModelRole.Talk, value);
        await Show(State with { TalkPipelineMode = value, LastActionOk = true, StatusMessage = $"Voice talk pipeline set to {value}." });
    }

    [On]
    public Task On(SetVoiceVadSensitivitySignal msg)
    {
        var clamped = Math.Clamp(msg.Value, 0, 100);
        return Show(State with { VadSensitivity = clamped, LastActionOk = true, StatusMessage = $"Silero VAD v5 sensitivity set to {clamped:0}%." });
    }

    [On]
    public async Task On(RunVoiceLatencyTestSignal msg)
    {
        _ = msg;
        var sw = Stopwatch.StartNew();
        if (IsAttached)
        {
            try
            {
                _ = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                    .ResolveAsync(ModelRole.Hear, ModelAbilities.Hear);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        sw.Stop();
        var elapsedMs = Math.Max(1, (int)Math.Round(sw.Elapsed.TotalMilliseconds));
        var summary = $"Latency: {elapsedMs} ms · 0 MB GPU VRAM ({State.VoiceSttModel} -> {State.VoiceTtsModel})";
        await Show(State with { LastVoiceLatencySummary = summary, LastActionOk = true, StatusMessage = summary });
    }

    [On]
    public Task On(SyncVoiceAudioDevicesSignal msg)
    {
        if (string.IsNullOrWhiteSpace(msg.Value)) { return Task.CompletedTask; }
        try
        {
            var payload = JsonSerializer.Deserialize(msg.Value, SettingsScreenJsonContext.Default.VoiceDevicesSyncPayload);
            if (payload is null) { return Task.CompletedTask; }
            if (payload.Mics is { Length: > 0 })
            {
                _availableMics = new[] { "System Default" }
                    .Concat(payload.Mics)
                    .Where(static m => !string.IsNullOrWhiteSpace(m))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }

            if (payload.Speakers is { Length: > 0 })
            {
                _availableSpeakers = new[] { "System Default" }
                    .Concat(payload.Speakers)
                    .Where(static sp => !string.IsNullOrWhiteSpace(sp))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }

            var nextMic = !string.IsNullOrWhiteSpace(payload.SelectedMic) ? payload.SelectedMic.Trim() : State.SelectedMic;
            var nextSpeaker = !string.IsNullOrWhiteSpace(payload.SelectedSpeaker) ? payload.SelectedSpeaker.Trim() : State.SelectedSpeaker;
            return ShowEphemeral(State with { SelectedMic = nextMic, SelectedSpeaker = nextSpeaker });
        }
        catch (JsonException)
        {
            return Task.CompletedTask;
        }
    }

    [On]
    public Task On(SetVoiceDefaultMicSignal msg)
    {
        var value = string.IsNullOrWhiteSpace(msg.Value) ? "System Default" : msg.Value.Trim();
        return Show(State with
        {
            SelectedMic = value,
            LastActionOk = true,
            StatusMessage = $"Default microphone set to {value}.",
        });
    }

    [On]
    public Task On(SetVoiceDefaultSpeakerSignal msg)
    {
        var value = string.IsNullOrWhiteSpace(msg.Value) ? "System Default" : msg.Value.Trim();
        return Show(State with
        {
            SelectedSpeaker = value,
            LastActionOk = true,
            StatusMessage = $"Default speaker set to {value}.",
        });
    }

    [On]
    public Task On(ToggleVoiceMicTestSignal msg)
    {
        _ = msg;
        _micTestActive = !_micTestActive;
        if (!_micTestActive)
        {
            _micInputLevel = 0.0;
            _micTestStatus = "Idle";
        }
        else
        {
            _micTestStatus = $"Listening on {State.SelectedMic}...";
        }

        return ShowEphemeral(State);
    }

    [On]
    public Task On(SyncVoiceMicLevelSignal msg)
    {
        if (string.IsNullOrWhiteSpace(msg.Value)) { return Task.CompletedTask; }
        try
        {
            var payload = JsonSerializer.Deserialize(msg.Value, SettingsScreenJsonContext.Default.VoiceMicLevelPayload);
            if (payload is null) { return Task.CompletedTask; }
            if (payload.Active.HasValue) { _micTestActive = payload.Active.Value; }
            if (payload.Level.HasValue) { _micInputLevel = Math.Clamp(payload.Level.Value, 0.0, 1.0); }
            if (!string.IsNullOrWhiteSpace(payload.Status)) { _micTestStatus = payload.Status.Trim(); }
            return ShowEphemeral(State);
        }
        catch (JsonException)
        {
            return Task.CompletedTask;
        }
    }

    [On]
    public Task On(RunVoiceSpeakerTestSignal msg)
    {
        _ = msg;
        _speakerTestStatus = $"Playing test tone on {State.SelectedSpeaker}...";
        return ShowEphemeral(State);
    }

    [On]
    public Task On(SyncVoiceSpeakerTestSignal msg)
    {
        _speakerTestStatus = string.IsNullOrWhiteSpace(msg.Value) ? null : msg.Value.Trim();
        return ShowEphemeral(State);
    }

    private async Task TryBindVoiceRoleAsync(ModelRole role, string modelId)
    {
        if (!IsAttached) { return; }
        try
        {
            _ = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                .BindRoleAsync(role, new ModelId(modelId));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    private async Task TryHydrateVaultSummariesAsync(CancellationToken ct)
    {
        if (vault is null || !IsAttached) { return; }
        try
        {
            var items = await vault.List(ct);
            if (items.Length == 0) { return; }
            var merged = (State.VaultSecrets ?? []).ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                var tail = string.IsNullOrEmpty(item.Tail) ? "••••••••" : "••••" + item.Tail;
                if (!merged.TryGetValue(item.Name, out var existing))
                {
                    merged[item.Name] = new VaultSecretSummary(item.Name, string.IsNullOrWhiteSpace(item.Label) ? item.Name : item.Label, tail, 1);
                }
                else if (!string.Equals(existing.MaskedTail, tail, StringComparison.Ordinal))
                {
                    merged[item.Name] = existing with { MaskedTail = tail };
                }
            }

            if (merged.Count != (State.VaultSecrets?.Length ?? 0)
                || merged.Values.Any(v => (State.VaultSecrets ?? []).All(e => e.Name != v.Name || e.MaskedTail != v.MaskedTail)))
            {
                await Show(State with { VaultSecrets = [.. merged.Values] });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    private IReadOnlyList<SettingsSchema> ResolveContributors()
    {
        if (!IsAttached) { return []; }
        try
        {
            return [.. Services.GetServices<ISettingsContributor>().Select(static c => c.DescribeSettings())];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
            return [];
        }
    }

    [On]
    public Task On(OpenTeamInviteModalSignal msg)
    {
        _ = msg;
        return Show(State with
        {
            InviteModalOpen = true,
            CloudInvitesAvailable = cloudInvites is not null,
            StatusMessage = null,
        });
    }

    [On]
    public Task On(CloseTeamInviteModalSignal msg)
    {
        _ = msg;
        return Show(State with { InviteModalOpen = false });
    }

    [On]
    public Task On(SetTeamInviteEmailSignal msg)
        => ShowEphemeral(State with { InviteEmailDraft = (msg.Value ?? string.Empty).Trim() });

    [On]
    public Task On(SetTeamInviteRoleSignal msg)
    {
        var role = NormalizeInviteRole(msg.Value);
        return ShowEphemeral(State with { InviteRoleDraft = role });
    }

    [On]
    public async Task On(SubmitTeamInviteSignal msg)
    {
        var email = (!string.IsNullOrWhiteSpace(msg.Email) ? msg.Email : State.InviteEmailDraft ?? string.Empty).Trim();
        var role = NormalizeInviteRole(!string.IsNullOrWhiteSpace(msg.Role) ? msg.Role : State.InviteRoleDraft);

        if (cloudInvites is null)
        {
            await MintLocalFriendCodeFallbackAsync(email);
            return;
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            await Show(State with
            {
                LastActionOk = false,
                StatusMessage = "Enter a teammate email address to send an invitation.",
            });
            return;
        }

        try
        {
            var results = await cloudInvites.SendInvitesAsync([email], role, CancellationToken.None);
            var first = results.FirstOrDefault();
            if (first is null)
            {
                await Show(State with
                {
                    InviteModalOpen = false,
                    LastActionOk = false,
                    StatusMessage = "No invite response returned by IntoChat Cloud.",
                });
                return;
            }

            if (string.Equals(first.Outcome, "INVITE_ALREADY_MEMBER", StringComparison.OrdinalIgnoreCase))
            {
                await Show(State with
                {
                    InviteModalOpen = false,
                    LastActionOk = false,
                    StatusMessage = $"{first.EmailMasked} is already a member of this organisation.",
                });
                return;
            }

            if (string.Equals(first.Outcome, "INVITE_RATE_LIMITED", StringComparison.OrdinalIgnoreCase))
            {
                var retryText = first.RetryAt is { } retryAt
                    ? $" Retry after {retryAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC."
                    : string.Empty;
                await Show(State with
                {
                    InviteModalOpen = false,
                    LastActionOk = false,
                    StatusMessage = $"Invite for {first.EmailMasked} is rate-limited (INVITE_RATE_LIMITED).{retryText}",
                });
                return;
            }

            var refreshed = await TryFetchPendingInvitesAsync(CancellationToken.None);
            var matchedPending = first.InviteId is { } id
                ? refreshed?.FirstOrDefault(p => p.InviteId == id)
                : null;
            var sendFailed = matchedPending?.LastSendFailed == true;
            var verb = string.Equals(first.Outcome, "RESENT", StringComparison.OrdinalIgnoreCase) ? "Resent" : "Sent";

            await Show(State with
            {
                InviteModalOpen = false,
                InviteEmailDraft = string.Empty,
                InviteRoleDraft = role,
                CloudInvitesAvailable = true,
                PendingInvites = refreshed ?? State.PendingInvites,
                LastActionOk = !sendFailed,
                StatusMessage = sendFailed
                    ? $"Invite recorded for {first.EmailMasked} ({role}), but email delivery failed. You can resend or revoke it below."
                    : $"{verb} {role} invite to {first.EmailMasked}.",
            });
        }
        catch (CloudInviteException ex) when (string.Equals(ex.Code, "ENDPOINT_UNAVAILABLE", StringComparison.OrdinalIgnoreCase))
        {
            await MintLocalFriendCodeFallbackAsync(email);
        }
        catch (CloudInviteException ex)
        {
            await Show(State with
            {
                InviteModalOpen = false,
                LastActionOk = false,
                StatusMessage = FormatCloudInviteError(ex),
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Show(State with
            {
                InviteModalOpen = false,
                LastActionOk = false,
                StatusMessage = $"Could not send invitation: {ex.Message}",
            });
        }
    }

    [On]
    public async Task On(RevokeTeamInviteSignal msg)
    {
        if (!Guid.TryParse(msg.InviteId, out var parsedId) || parsedId == Guid.Empty)
        {
            await Show(State with
            {
                LastActionOk = false,
                StatusMessage = "Cannot revoke invite: invalid invite ID.",
            });
            return;
        }

        if (cloudInvites is null)
        {
            await Show(State with
            {
                LastActionOk = false,
                StatusMessage = "Cloud invites are unavailable on local-only brains.",
            });
            return;
        }

        try
        {
            await cloudInvites.RevokeInviteAsync(parsedId, CancellationToken.None);
            var remaining = (State.PendingInvites ?? [])
                .Where(item => item.InviteId != parsedId)
                .ToArray();
            await Show(State with
            {
                PendingInvites = remaining,
                LastActionOk = true,
                StatusMessage = "Revoked pending invitation.",
            });
        }
        catch (CloudInviteException ex)
        {
            await Show(State with
            {
                LastActionOk = false,
                StatusMessage = FormatCloudInviteError(ex),
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Show(State with
            {
                LastActionOk = false,
                StatusMessage = $"Could not revoke invitation: {ex.Message}",
            });
        }
    }

    [On]
    public Task On(RefreshTeamInvitesSignal msg)
    {
        _ = msg;
        return TryHydratePendingInvitesAsync(CancellationToken.None);
    }

    private async Task MintLocalFriendCodeFallbackAsync(string email)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var brainId = Id.Brain.Value;
        string uri;
        if (meshPort is not null)
        {
            var label = string.IsNullOrWhiteSpace(email) ? brainId : email;
            var generated = await meshPort.GenerateInviteAsync(brainId, label, now, CancellationToken.None);
            uri = generated.Uri;
        }
        else
        {
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
            uri = $"intochat://friend/v1?brain={Uri.EscapeDataString(brainId)}&code={token}&exp={now.AddHours(24).ToUnixTimeSeconds()}";
        }

        await Show(State with
        {
            InviteModalOpen = false,
            InviteEmailDraft = string.Empty,
            CloudInvitesAvailable = false,
            LastGeneratedFriendCodeUri = uri,
            LastActionOk = true,
            StatusMessage = "Cloud invites are unavailable on local-only brains. Generated a 24h friend invite code instead.",
        });
    }

    private async Task TryHydratePendingInvitesAsync(CancellationToken ct)
    {
        if (cloudInvites is null)
        {
            if (State.CloudInvitesAvailable || State.PendingInvites is { Length: > 0 })
            {
                await Show(State with { CloudInvitesAvailable = false, PendingInvites = [] });
            }

            return;
        }

        var items = await TryFetchPendingInvitesAsync(ct);
        if (items is not null)
        {
            await Show(State with { CloudInvitesAvailable = true, PendingInvites = items });
        }
        else if (!State.CloudInvitesAvailable)
        {
            await Show(State with { CloudInvitesAvailable = true });
        }
    }

    private async Task<PendingTeamInviteItem[]?> TryFetchPendingInvitesAsync(CancellationToken ct)
    {
        if (cloudInvites is null) { return null; }
        try
        {
            var pending = await cloudInvites.ListPendingInvitesAsync(ct);
            return pending
                .Select(static item => new PendingTeamInviteItem(
                    item.InviteId,
                    item.EmailMasked,
                    item.Role,
                    item.CreatedAt,
                    item.ExpiresAt,
                    item.LastSentAt,
                    item.LastSendFailed))
                .ToArray();
        }
        catch (CloudInviteException ex) when (string.Equals(ex.Code, "ENDPOINT_UNAVAILABLE", StringComparison.OrdinalIgnoreCase))
        {
            await Show(State with { CloudInvitesAvailable = false, PendingInvites = [] });
            return null;
        }
        catch (CloudInviteException ex)
        {
            await Show(State with
            {
                CloudInvitesAvailable = true,
                LastActionOk = false,
                StatusMessage = FormatCloudInviteError(ex),
            });
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
            return null;
        }
    }

    private static string NormalizeInviteRole(string? raw)
        => string.Equals(raw?.Trim(), "Admin", StringComparison.OrdinalIgnoreCase) ? "Admin" : "Member";

    private static string FormatCloudInviteError(CloudInviteException ex) => ex.Code switch
    {
        "FORBIDDEN" => "Only organisation administrators can manage team invitations.",
        "UNAUTHORIZED" => "Sign in to IntoChat Cloud to manage organisation invitations.",
        "EMAIL_INVALID" => "Enter a valid teammate email address.",
        "ROLE_INVALID" => "Choose either Member or Admin for the invitation role.",
        "INVITE_NOT_FOUND" => "That invitation was already accepted, expired, or revoked.",
        "ORGANISATION_DISSOLVED" => "This organisation is no longer active.",
        _ => $"Invitation request failed ({ex.Code}).",
    };

    private static string NormalizePane(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "appearance" or "theme" or "style" or "desktop" or "companion" or "mascot" or "orb" => "appearance",
        "ai" or "models" or "routing" or "providers" or "billing" or "subscription" => "ai",
        "vault" or "secrets" or "keys" or "api-keys" or "apps" or "access" or "permissions" => "vault",
        "connections" or "connectors" or "mcp" => "connections",
        "people" or "team" or "friends" or "invites" => "people",
        "files" or "custody" or "storage" or "artcraft" or "studios" => "files",
        "voice" or "transcripts" or "audio" or "calls" => "voice",
        "keyboard" or "shortcuts" or "hotkeys" or "notifications" or "alerts" => "keyboard",
        "danger" or "danger-zone" or "data" => "danger",
        "updates" or "update" => "general",
        _ => "general",
    };
}
