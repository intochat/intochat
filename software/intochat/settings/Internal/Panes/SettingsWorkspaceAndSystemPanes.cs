using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Software.Settings.Internal.Panes;

internal static class SettingsWorkspaceAndSystemPanes
{
    public static Node RenderVoice(SettingsShellState s, IReadOnlyList<SettingsSchema> contributors)
    {
        var children = new List<Node>
        {
            new Heading("Voice & Transcripts", 2, "Default call transcription -> Brain Memory & TTS voices."),
            Layout.Panel(
                key: "panel:voice",
                title: "Audio & Transcription",
                child: Layout.VStack(
                    Space.Sm,
                    new SettingRow(
                        Key: "row:auto-transcribe",
                        Title: "Auto-Transcribe Calls to Brain Memory",
                        Description: "Default ON for both human huddles and Assistant voice sessions.",
                        Control: new Toggle("toggle:auto-transcribe", "Enabled", s.AutoTranscribeCalls, ScreenCommands.Sends(new ToggleSettingFlagSignal("voice.auto-transcribe", !s.AutoTranscribeCalls)))),
                    new SettingRow(
                        Key: "row:noise-suppression",
                        Title: "Noise Suppression & Echo Cancellation",
                        Description: "Hardware-accelerated voice isolation for studio and array microphones.",
                        Control: new Toggle("toggle:noise-suppression", "Enabled", s.NoiseSuppression, ScreenCommands.Sends(new ToggleSettingFlagSignal("voice.noise-suppression", !s.NoiseSuppression)))),
                    new SettingRow(
                        Key: "row:natural-tts",
                        Title: "Natural TTS Voice Replies",
                        Description: "Reads short Assistant responses aloud when invoked via microphone.",
                        Control: new Toggle("toggle:natural-tts", "Enabled", s.NaturalTtsReplies, ScreenCommands.Sends(new ToggleSettingFlagSignal("voice.natural-tts", !s.NaturalTtsReplies)))))),
        };
        SettingsVaultAndAccessPanes.AppendContributors(children, contributors, SettingsSectionId.Voice);
        return Layout.VStack(Space.Lg, [.. children]);
    }

    public static Node RenderPeople(SettingsShellState s, IReadOnlyList<SettingsSchema> contributors)
    {
        var children = new List<Node>
        {
            new Heading("People & Friends", 2, "24h Friend Codes, @handles & Org Roles."),
            Layout.Panel(
                key: "panel:people",
                title: "Invites & Mesh Security",
                child: Layout.VStack(
                    Space.Sm,
                    new SettingRow(
                        Key: "row:invite-code",
                        Title: "24h Friend Invite Code (NORD-4821)",
                        Description: "Share a rotating code to pair trusted friends for E2EE DMs and Spaces.",
                        Control: new Button("btn:copy-invite-code", "Copy Code", Intent: new Intent(IntentKind.Copy, "NORD-4821"), Variant: ButtonVariant.Secondary, Icon: "copy").WithSize(ControlSize.Sm)),
                    new SettingRow(
                        Key: "row:room-safe-ai",
                        Title: "Allow Room-Safe AI in Shared Spaces",
                        Description: "Assistant only sees messages inside that room — never private files.",
                        Control: new Toggle("toggle:room-safe-ai", "Enabled", s.AllowRoomSafeAi, ScreenCommands.Sends(new ToggleSettingFlagSignal("people.room-safe-ai", !s.AllowRoomSafeAi)))),
                    new SettingRow(
                        Key: "row:require-2fa",
                        Title: "Require 2FA for New Mesh Devices",
                        Description: "Prompts hardware key or authenticator before joining your mesh.",
                        Control: new Toggle("toggle:require-2fa", "Required", s.Require2FaForMesh, ScreenCommands.Sends(new ToggleSettingFlagSignal("people.require-2fa", !s.Require2FaForMesh)))))),
        };
        SettingsVaultAndAccessPanes.AppendContributors(children, contributors, SettingsSectionId.People);
        return Layout.VStack(Space.Lg, [.. children]);
    }

    public static Node RenderNotifications(SettingsShellState s) => Layout.VStack(
        Space.Lg,
        new Heading("Notifications", 2, "In-app alerts, email digests & quiet hours."),
        Layout.Panel(
            key: "panel:notifications",
            title: "Alerts & Sound",
            child: Layout.VStack(
                Space.Sm,
                new SettingRow(
                    Key: "row:desktop-banners",
                    Title: "Desktop Banners for Mentions & Calls",
                    Description: "Shows native Windows toast alerts for incoming huddles and DMs.",
                    Control: new Toggle("toggle:desktop-banners", "Enabled", s.DesktopBanners, ScreenCommands.Sends(new ToggleSettingFlagSignal("notifications.banners", !s.DesktopBanners)))),
                new SettingRow(
                    Key: "row:quiet-hours",
                    Title: "Quiet Hours (22:00 – 08:00)",
                    Description: "Silences non-urgent task reminders while keeping urgent calls active.",
                    Control: new Toggle("toggle:quiet-hours", "Enabled", s.QuietHours, ScreenCommands.Sends(new ToggleSettingFlagSignal("notifications.quiet-hours", !s.QuietHours)))),
                new SettingRow(
                    Key: "row:sound-effects",
                    Title: "Sound Effects on Message Sent",
                    Description: "Subtle editorial chime when Assistant finishes long background tasks.",
                    Control: new Toggle("toggle:sound-effects", "Enabled", s.SoundEffects, ScreenCommands.Sends(new ToggleSettingFlagSignal("notifications.sounds", !s.SoundEffects)))))));

    public static Node RenderKeyboard(SettingsShellState s) => Layout.VStack(
        Space.Lg,
        new Heading("Keyboard (Ctrl + /)", 2, "Global & window shortcuts reference."),
        Layout.Panel(
            key: "panel:keyboard",
            title: "Global & Window Hotkeys",
            child: Layout.VStack(
                Space.Sm,
                new SettingRow(
                    Key: "row:kb-command-center",
                    Title: "Open Command Center — Ctrl + /",
                    Description: "Universal launcher for apps, files, settings, and Ask Assistant.",
                    Control: Layout.HStack(
                        Space.Sm,
                        new KeyCap("Ctrl + /"),
                        new Toggle("toggle:kb-command-center", "Enabled", s.HotkeyCommandCenter, ScreenCommands.Sends(new ToggleSettingFlagSignal("keyboard.command-center", !s.HotkeyCommandCenter))))),
                new SettingRow(
                    Key: "row:kb-new-chat",
                    Title: "New Chat Session — Ctrl + N",
                    Description: "Opens a fresh conversation thread immediately.",
                    Control: Layout.HStack(
                        Space.Sm,
                        new KeyCap("Ctrl + N"),
                        new Toggle("toggle:kb-new-chat", "Enabled", s.HotkeyNewChat, ScreenCommands.Sends(new ToggleSettingFlagSignal("keyboard.new-chat", !s.HotkeyNewChat))))),
                new SettingRow(
                    Key: "row:kb-settings",
                    Title: "Open Settings Window — Ctrl + ,",
                    Description: "Launches dedicated native Settings window.",
                    Control: Layout.HStack(
                        Space.Sm,
                        new KeyCap("Ctrl + ,"),
                        new Toggle("toggle:kb-settings", "Enabled", s.HotkeySettings, ScreenCommands.Sends(new ToggleSettingFlagSignal("keyboard.settings", !s.HotkeySettings))))))));

    public static Node RenderDanger(SettingsShellState s) => Layout.VStack(
        Space.Lg,
        new Heading("Danger Zone", 2, "Export all sovereign data or reset local cache."),
        Layout.Panel(
            key: "panel:danger-zone",
            title: "Irreversible & Custody Actions",
            child: Layout.VStack(
                Space.Sm,
                new SettingRow(
                    Key: "row:danger-export",
                    Title: "Export All Sovereign Data",
                    Description: "Download an encrypted archive of chats, memories, notes, and settings.",
                    Control: new Button("btn:danger-export", "Export Archive", Variant: ButtonVariant.Secondary, Icon: "folder-open").Sends(new TriggerDangerActionSignal("export")).WithSize(ControlSize.Sm)),
                new SettingRow(
                    Key: "row:danger-reset-cache",
                    Title: "Reset Local Brain Cache",
                    Description: "Clears derived vector indexes without touching your source files.",
                    Control: new Button("btn:danger-reset-cache", "Reset Cache", Variant: ButtonVariant.Secondary, Icon: "refresh-cw").Sends(new TriggerDangerActionSignal("reset-cache")).WithSize(ControlSize.Sm)),
                new SettingRow(
                    Key: "row:danger-delete-workspace",
                    Title: "Delete Workspace & Account",
                    Description: "Permanently erases local vault keys and revokes all mesh device pairings.",
                    Control: new Button("btn:danger-delete-workspace", "Delete Account", Variant: ButtonVariant.DangerPrimary, Icon: "triangle-alert").Sends(new TriggerDangerActionSignal("delete-workspace")).WithSize(ControlSize.Sm)))),
        !string.IsNullOrWhiteSpace(s.StatusMessage)
            ? new StatusPill(s.LastActionOk ? StatusKind.Done : StatusKind.Error, s.StatusMessage)
            : null);
}
