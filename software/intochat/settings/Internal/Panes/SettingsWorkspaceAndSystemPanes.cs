using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;

namespace IntoChat.Software.Settings.Internal.Panes;

internal static class SettingsWorkspaceAndSystemPanes
{
    public static Node RenderVoice(SettingsShellState s, IReadOnlyList<SettingsSchema> contributors)
    {
        var children = new List<Node>
        {
            Ui.Heading("Voice & Transcripts", 2, "Default call transcription -> Brain Memory & TTS voices."),
            Ui.Panel(
                key: "panel:voice",
                title: "Audio & Transcription",
                child: Ui.VStack(
                    Space.Sm,
                    Ui.SettingRow(
                        key: "row:auto-transcribe",
                        title: "Auto-Transcribe Calls to Brain Memory",
                        description: "Default ON for both human huddles and Assistant voice sessions.",
                        control: Ui.Toggle("toggle:auto-transcribe", "Enabled", s.AutoTranscribeCalls, new ToggleSettingFlagSignal("voice.auto-transcribe", !s.AutoTranscribeCalls))),
                    Ui.SettingRow(
                        key: "row:noise-suppression",
                        title: "Noise Suppression & Echo Cancellation",
                        description: "Hardware-accelerated voice isolation for studio and array microphones.",
                        control: Ui.Toggle("toggle:noise-suppression", "Enabled", s.NoiseSuppression, new ToggleSettingFlagSignal("voice.noise-suppression", !s.NoiseSuppression))),
                    Ui.SettingRow(
                        key: "row:natural-tts",
                        title: "Natural TTS Voice Replies",
                        description: "Reads short Assistant responses aloud when invoked via microphone.",
                        control: Ui.Toggle("toggle:natural-tts", "Enabled", s.NaturalTtsReplies, new ToggleSettingFlagSignal("voice.natural-tts", !s.NaturalTtsReplies))))),
        };
        SettingsVaultAndAccessPanes.AppendContributors(children, contributors, SettingsSectionId.Voice);
        return Ui.VStack(Space.Lg, [.. children]);
    }

    public static Node RenderPeople(SettingsShellState s, IReadOnlyList<SettingsSchema> contributors)
    {
        var children = new List<Node>
        {
            Ui.Heading("People & Friends", 2, "24h Friend Codes, @handles & Org Roles."),
            Ui.Panel(
                key: "panel:people",
                title: "Invites & Mesh Security",
                child: Ui.VStack(
                    Space.Sm,
                    Ui.SettingRow(
                        key: "row:invite-code",
                        title: "24h Friend Invite Code (NORD-4821)",
                        description: "Share a rotating code to pair trusted friends for E2EE DMs and Spaces.",
                        control: Ui.Button("btn:copy-invite-code", "Copy Code", new Intent(IntentKind.Copy, "NORD-4821"), ButtonVariant.Secondary, icon: "copy", small: true)),
                    Ui.SettingRow(
                        key: "row:room-safe-ai",
                        title: "Allow Room-Safe AI in Shared Spaces",
                        description: "Assistant only sees messages inside that room — never private files.",
                        control: Ui.Toggle("toggle:room-safe-ai", "Enabled", s.AllowRoomSafeAi, new ToggleSettingFlagSignal("people.room-safe-ai", !s.AllowRoomSafeAi))),
                    Ui.SettingRow(
                        key: "row:require-2fa",
                        title: "Require 2FA for New Mesh Devices",
                        description: "Prompts hardware key or authenticator before joining your mesh.",
                        control: Ui.Toggle("toggle:require-2fa", "Required", s.Require2FaForMesh, new ToggleSettingFlagSignal("people.require-2fa", !s.Require2FaForMesh))))),
        };
        SettingsVaultAndAccessPanes.AppendContributors(children, contributors, SettingsSectionId.People);
        return Ui.VStack(Space.Lg, [.. children]);
    }

    public static Node RenderNotifications(SettingsShellState s) => Ui.VStack(
        Space.Lg,
        Ui.Heading("Notifications", 2, "In-app alerts, email digests & quiet hours."),
        Ui.Panel(
            key: "panel:notifications",
            title: "Alerts & Sound",
            child: Ui.VStack(
                Space.Sm,
                Ui.SettingRow(
                    key: "row:desktop-banners",
                    title: "Desktop Banners for Mentions & Calls",
                    description: "Shows native Windows toast alerts for incoming huddles and DMs.",
                    control: Ui.Toggle("toggle:desktop-banners", "Enabled", s.DesktopBanners, new ToggleSettingFlagSignal("notifications.banners", !s.DesktopBanners))),
                Ui.SettingRow(
                    key: "row:quiet-hours",
                    title: "Quiet Hours (22:00 – 08:00)",
                    description: "Silences non-urgent task reminders while keeping urgent calls active.",
                    control: Ui.Toggle("toggle:quiet-hours", "Enabled", s.QuietHours, new ToggleSettingFlagSignal("notifications.quiet-hours", !s.QuietHours))),
                Ui.SettingRow(
                    key: "row:sound-effects",
                    title: "Sound Effects on Message Sent",
                    description: "Subtle editorial chime when Assistant finishes long background tasks.",
                    control: Ui.Toggle("toggle:sound-effects", "Enabled", s.SoundEffects, new ToggleSettingFlagSignal("notifications.sounds", !s.SoundEffects))))));

    public static Node RenderKeyboard(SettingsShellState s) => Ui.VStack(
        Space.Lg,
        Ui.Heading("Keyboard (Ctrl + /)", 2, "Global & window shortcuts reference."),
        Ui.Panel(
            key: "panel:keyboard",
            title: "Global & Window Hotkeys",
            child: Ui.VStack(
                Space.Sm,
                Ui.SettingRow(
                    key: "row:kb-command-center",
                    title: "Open Command Center — Ctrl + /",
                    description: "Universal launcher for apps, files, settings, and Ask Assistant.",
                    control: Ui.HStack(
                        Space.Sm,
                        Ui.KeyCap("Ctrl + /"),
                        Ui.Toggle("toggle:kb-command-center", "Enabled", s.HotkeyCommandCenter, new ToggleSettingFlagSignal("keyboard.command-center", !s.HotkeyCommandCenter)))),
                Ui.SettingRow(
                    key: "row:kb-new-chat",
                    title: "New Chat Session — Ctrl + N",
                    description: "Opens a fresh conversation thread immediately.",
                    control: Ui.HStack(
                        Space.Sm,
                        Ui.KeyCap("Ctrl + N"),
                        Ui.Toggle("toggle:kb-new-chat", "Enabled", s.HotkeyNewChat, new ToggleSettingFlagSignal("keyboard.new-chat", !s.HotkeyNewChat)))),
                Ui.SettingRow(
                    key: "row:kb-settings",
                    title: "Open Settings Window — Ctrl + ,",
                    description: "Launches dedicated native Settings window.",
                    control: Ui.HStack(
                        Space.Sm,
                        Ui.KeyCap("Ctrl + ,"),
                        Ui.Toggle("toggle:kb-settings", "Enabled", s.HotkeySettings, new ToggleSettingFlagSignal("keyboard.settings", !s.HotkeySettings)))))));

    public static Node RenderDanger(SettingsShellState s) => Ui.VStack(
        Space.Lg,
        Ui.Heading("Danger Zone", 2, "Export all sovereign data or reset local cache."),
        Ui.Panel(
            key: "panel:danger-zone",
            title: "Irreversible & Custody Actions",
            child: Ui.VStack(
                Space.Sm,
                Ui.SettingRow(
                    key: "row:danger-export",
                    title: "Export All Sovereign Data",
                    description: "Download an encrypted archive of chats, memories, notes, and settings.",
                    control: Ui.Button("btn:danger-export", "Export Archive", new TriggerDangerActionSignal("export"), ButtonVariant.Secondary, icon: "folder-open", small: true)),
                Ui.SettingRow(
                    key: "row:danger-reset-cache",
                    title: "Reset Local Brain Cache",
                    description: "Clears derived vector indexes without touching your source files.",
                    control: Ui.Button("btn:danger-reset-cache", "Reset Cache", new TriggerDangerActionSignal("reset-cache"), ButtonVariant.Secondary, icon: "refresh-cw", small: true)),
                Ui.SettingRow(
                    key: "row:danger-delete-workspace",
                    title: "Delete Workspace & Account",
                    description: "Permanently erases local vault keys and revokes all mesh device pairings.",
                    control: Ui.Button("btn:danger-delete-workspace", "Delete Account", new TriggerDangerActionSignal("delete-workspace"), ButtonVariant.Ghost, icon: "triangle-alert", small: true)))),
        !string.IsNullOrWhiteSpace(s.StatusMessage)
            ? Ui.StatusPill(s.LastActionOk ? StatusKind.Done : StatusKind.Error, s.StatusMessage)
            : null);
}
