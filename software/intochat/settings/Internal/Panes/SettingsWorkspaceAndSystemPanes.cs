using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Software.Settings.Internal.Panes;

internal sealed record VoiceHardwareViewState(
    string[] AvailableMics,
    string[] AvailableSpeakers,
    bool MicTestActive = false,
    double MicInputLevel = 0.0,
    string MicTestStatus = "Idle",
    string? SpeakerTestStatus = null)
{
    public static readonly VoiceHardwareViewState Default = new(["System Default"], ["System Default"]);
}

internal static class SettingsWorkspaceAndSystemPanes
{
    private static readonly ComboBoxOption[] SttModels =
    [
        new("parakeet-tdt-0.6b-v3", "Parakeet-TDT-0.6B-v3 (CPU ONNX · 25 langs)"),
        new("moonshine-tiny", "Moonshine-Tiny (CPU ONNX · 35 MB)"),
        new("whisper-large-v3-turbo", "Whisper-Large-v3-Turbo (INT8)"),
    ];

    private static readonly ComboBoxOption[] TtsModels =
    [
        new("kokoro-82m", "Kokoro-82M (Apache-2.0 · CPU ONNX)"),
        new("piper-vits", "Piper VITS (MIT · Ultra-Light CPU)"),
        new("caramel-2-mlx-48khz", "Caramel-2 MLX 48 kHz (Apple Silicon)"),
    ];

    private static readonly ComboBoxOption[] TalkModes =
    [
        new("cascaded-local", "Cascaded Local (<50ms barge-in)"),
        new("cloud-realtime", "Cloud Realtime"),
    ];

    public static Node RenderVoice(
        SettingsShellState s,
        IReadOnlyList<SettingsSchema> contributors,
        VoiceHardwareViewState? hardware = null)
    {
        var hw = hardware ?? VoiceHardwareViewState.Default;
        var selectedMic = string.IsNullOrWhiteSpace(s.SelectedMic) ? "System Default" : s.SelectedMic;
        var selectedSpeaker = string.IsNullOrWhiteSpace(s.SelectedSpeaker) ? "System Default" : s.SelectedSpeaker;
        var micOptions = new[] { "System Default" }
            .Concat(hw.AvailableMics)
            .Append(selectedMic)
            .Where(static m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(static m => new ComboBoxOption(m, m))
            .ToArray();
        var speakerOptions = new[] { "System Default" }
            .Concat(hw.AvailableSpeakers)
            .Append(selectedSpeaker)
            .Where(static sp => !string.IsNullOrWhiteSpace(sp))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(static sp => new ComboBoxOption(sp, sp))
            .ToArray();
        var latencyText = !string.IsNullOrWhiteSpace(s.LastVoiceLatencySummary)
            ? s.LastVoiceLatencySummary
            : "Ready · 0 MB GPU VRAM (CPU Perception)";
        var speakerStatus = !string.IsNullOrWhiteSpace(hw.SpeakerTestStatus)
            ? hw.SpeakerTestStatus
            : $"Ready · {selectedSpeaker}";
        var children = new List<Node>
        {
            Layout.HStack(
                Space.Sm,
                new Heading("Voice & Transcripts", 2, "Local CPU ONNX perception (Silero VAD v5 + STT + TTS) with 0 MB GPU VRAM."),
                new Badge("0 MB GPU VRAM", "done")),
            Layout.Panel(
                key: "panel:voice-hardware",
                title: "Audio Devices & Hardware Test",
                subtitle: "Choose default input and output hardware for Calls and verify microphone activity and speaker playback locally.",
                child: Layout.VStack(
                    Space.Sm,
                    new SettingRow(
                        Key: "row:voice-mic",
                        Title: "Default Microphone",
                        Description: "Synchronized with Calls and updated automatically when devices connect or disconnect.",
                        Control: new Select("select:voice-mic", "Microphone", selectedMic, micOptions, ScreenCommands.Sends(new SetVoiceDefaultMicSignal()))),
                    new SettingRow(
                        Key: "row:voice-speaker",
                        Title: "Default Speaker",
                        Description: "Routes call playback and speaker test tones to your preferred output device.",
                        Control: new Select("select:voice-speaker", "Speaker", selectedSpeaker, speakerOptions, ScreenCommands.Sends(new SetVoiceDefaultSpeakerSignal()))),
                    new SettingRow(
                        Key: "row:voice-mic-test",
                        Title: "Microphone Input Check",
                        Description: "Verifies live microphone capture directly on this device, even when local voice models are offline.",
                        Control: Layout.VStack(
                            Space.Xs,
                            Layout.HStack(
                                Space.Sm,
                                new Button("btn:test-mic-input", hw.MicTestActive ? "Stop Mic Check" : "Test Microphone", Variant: ButtonVariant.Secondary, Icon: hw.MicTestActive ? "mic-off" : "mic").Sends(new ToggleVoiceMicTestSignal()).WithSize(ControlSize.Sm),
                                new StatusPill(hw.MicTestActive ? StatusKind.Working : StatusKind.Idle, hw.MicTestStatus)),
                            new ProgressBar("meter:voice-mic-level", Value: Math.Clamp(hw.MicInputLevel, 0.0, 1.0), Label: "Input Level", Tone: hw.MicTestActive ? "accent" : "neutral"))),
                    new SettingRow(
                        Key: "row:voice-speaker-test",
                        Title: "Speaker Test Tone",
                        Description: "Plays a short chime on the selected speaker to confirm output routing before joining a call.",
                        Control: Layout.HStack(
                            Space.Sm,
                            new Button("btn:test-speaker-tone", "Play Test Tone", Variant: ButtonVariant.Secondary, Icon: "volume-2").Sends(new RunVoiceSpeakerTestSignal()).WithSize(ControlSize.Sm),
                            new StatusPill(StatusKind.Done, speakerStatus))))),
            Layout.Panel(
                key: "panel:voice-models",
                title: "Local Perception & Voice Models",
                subtitle: "VAD, STT, and TTS run in-process on CPU/NPU so 100% of GPU VRAM stays reserved for LLMs.",
                child: Layout.VStack(
                    Space.Sm,
                    new SettingRow(
                        Key: "row:voice-stt",
                        Title: "Speech-to-Text (IHearModel)",
                        Description: "In-process Sherpa-ONNX transcription for calls, dictation, and notes.",
                        Control: new Select("select:voice-stt", "STT Model", s.VoiceSttModel, SttModels, ScreenCommands.Sends(new SetVoiceSttModelSignal()))),
                    new SettingRow(
                        Key: "row:voice-tts",
                        Title: "Text-to-Speech (ISpeakModel)",
                        Description: "Non-GPL G2P neural synthesis running on CPU.",
                        Control: new Select("select:voice-tts", "TTS Model", s.VoiceTtsModel, TtsModels, ScreenCommands.Sends(new SetVoiceTtsModelSignal()))),
                    new SettingRow(
                        Key: "row:voice-vad",
                        Title: "Silero VAD v5 Sensitivity",
                        Description: "Controls voice activity endpointing and instant barge-in threshold.",
                        Control: new Slider("slider:voice-vad", "Sensitivity", s.VadSensitivity, 0, 100, ScreenCommands.Sends(new SetVoiceVadSensitivitySignal()))),
                    new SettingRow(
                        Key: "row:voice-talk-mode",
                        Title: "Live Talk Pipeline (ITalkModel)",
                        Description: "Choose between 100% local cascaded voice or cloud realtime.",
                        Control: new SegmentedControl("segmented:voice-talk-mode", TalkModes, SelectedId: s.TalkPipelineMode, OnSelect: ScreenCommands.Sends(new SetVoiceTalkModeSignal()))),
                    new SettingRow(
                        Key: "row:voice-caramel2",
                        Title: "Apple Silicon Caramel-2 48 kHz Pack (macOS MLX)",
                        Description: "Optional studio-grade 48 kHz neural voice on Apple Silicon Macs.",
                        Control: new Toggle("toggle:caramel2-mlx", "Enabled", s.Caramel2MlxEnabled, ScreenCommands.Sends(new ToggleSettingFlagSignal("voice.caramel2-mlx", !s.Caramel2MlxEnabled)))),
                    new SettingRow(
                        Key: "row:voice-latency-test",
                        Title: "Mic & Voice Latency Probe",
                        Description: "Measures local perception pipeline readiness and GPU VRAM footprint.",
                        Control: Layout.HStack(
                            Space.Sm,
                            new Button("btn:test-voice-latency", "Test Mic & Voice Latency", Variant: ButtonVariant.Secondary, Icon: "mic").Sends(new RunVoiceLatencyTestSignal()).WithSize(ControlSize.Sm),
                            new StatusPill(StatusKind.Done, latencyText))))),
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

    private static readonly ComboBoxOption[] TeamInviteRoles =
    [
        new("Member", "Member"),
        new("Admin", "Admin"),
    ];

    public static Node RenderPeople(SettingsShellState s, IReadOnlyList<SettingsSchema> contributors)
    {
        var pending = s.PendingInvites ?? [];
        var pendingRows = new List<Node>();
        if (pending.Length == 0)
        {
            pendingRows.Add(new Text(
                s.CloudInvitesAvailable
                    ? "No pending invitations."
                    : "Pending cloud invitations appear here when signed in to an IntoChat Cloud organisation. Local-only brains use 24h friend invite codes.")
            {
                Tone = "muted",
            });
        }
        else
        {
            foreach (var invite in pending)
            {
                var statusPill = invite.LastSendFailed
                    ? new StatusPill(StatusKind.Error, "Send failed")
                    : new StatusPill(StatusKind.Done, "Sent");
                pendingRows.Add(new SettingRow(
                    Key: $"row:pending-invite:{invite.InviteId:D}",
                    Title: invite.EmailMasked,
                    Description: invite.LastSendFailed
                        ? $"Role: {invite.Role} · Delivery failed — resend or revoke"
                        : $"Role: {invite.Role} · Expires {invite.ExpiresAt:yyyy-MM-dd}",
                    Control: Layout.HStack(
                        Space.Sm,
                        new Badge(invite.Role, "neutral"),
                        statusPill,
                        new Button(
                            $"btn:revoke-invite:{invite.InviteId:D}",
                            "Revoke",
                            Variant: ButtonVariant.Ghost,
                            Icon: "trash-2")
                            .Sends(new RevokeTeamInviteSignal(invite.InviteId.ToString("D")))
                            .WithSize(ControlSize.Sm))));
            }
        }

        var children = new List<Node>
        {
            new Heading("People & Team", 2, "Team invitations, 24h Friend Codes, @handles & Org Roles."),
            Layout.Panel(
                key: "panel:people",
                title: "Invites & Mesh Security",
                child: Layout.VStack(
                    Space.Sm,
                    new SettingRow(
                        Key: "row:team-invite",
                        Title: "Invite a teammate",
                        Description: s.CloudInvitesAvailable
                            ? "Send a role-scoped invitation email (Member or Admin) to join this organisation."
                            : "Send an invitation or generate a 24h friend invite code on local-only brains.",
                        Control: new Button(
                            "btn:team-invite",
                            "Invite teammate",
                            Variant: ButtonVariant.Primary,
                            Icon: "user-plus")
                            .Sends(new OpenTeamInviteModalSignal())
                            .WithSize(ControlSize.Sm)),
                    new SettingRow(
                        Key: "row:invite-code",
                        Title: "24h Friend Invite Code",
                        Description: "Generate a rotating code in Mesh Devices to pair trusted friends for E2EE DMs and Spaces.",
                        Control: new Button("btn:open-mesh-pairing", "Open Mesh Devices", Intent: new Intent(IntentKind.OpenWindow, "mesh"), Variant: ButtonVariant.Secondary, Icon: "monitor-smartphone").WithSize(ControlSize.Sm)),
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
            Layout.Panel(
                key: "panel:pending-invites",
                title: "Pending invites",
                subtitle: "Manage outstanding organisation seats and revoke pending invitations.",
                child: Layout.VStack(
                    Space.Sm,
                    [
                        .. pendingRows,
                        s.CloudInvitesAvailable
                            ? new Button("btn:refresh-invites", "Refresh invites", Variant: ButtonVariant.Secondary, Icon: "refresh-cw")
                                .Sends(new RefreshTeamInvitesSignal())
                                .WithSize(ControlSize.Sm)
                            : null!,
                    ])),
        };

        if (!string.IsNullOrWhiteSpace(s.LastGeneratedFriendCodeUri))
        {
            children.Add(Layout.Panel(
                key: "panel:local-friend-code",
                title: "Generated 24h Friend Invite Code",
                child: new Text(s.LastGeneratedFriendCodeUri)));
        }

        if (!string.IsNullOrWhiteSpace(s.StatusMessage))
        {
            children.Add(new StatusPill(s.LastActionOk ? StatusKind.Done : StatusKind.Error, s.StatusMessage));
        }

        if (s.InviteModalOpen)
        {
            var selectedRole = string.Equals(s.InviteRoleDraft, "Admin", StringComparison.OrdinalIgnoreCase)
                ? "Admin"
                : "Member";
            children.Add(new ModalOverlay(
                Key: "modal:team-invite",
                Title: "Invite a teammate",
                OnClose: ScreenCommands.Sends(new CloseTeamInviteModalSignal()),
                Content: Layout.VStack(
                    Space.Md,
                    new Text(s.CloudInvitesAvailable
                        ? "Enter a teammate's email address and choose their organisation role."
                        : "This brain is running in local-only mode. Submitting will generate a 24h friend invite code fallback.")
                    {
                        Tone = "muted",
                    },
                    new TextBox(
                        Key: "textbox:team-invite-email",
                        Label: "Teammate email",
                        Value: s.InviteEmailDraft,
                        Placeholder: "teammate@company.com",
                        OnSubmit: ScreenCommands.Sends(new SetTeamInviteEmailSignal()),
                        LiveChange: true),
                    new Select(
                        "select:team-invite-role",
                        "Role",
                        selectedRole,
                        TeamInviteRoles,
                        ScreenCommands.Sends(new SetTeamInviteRoleSignal())),
                    Layout.HStack(
                        Space.Sm,
                        new Button("btn:team-invite-cancel", "Cancel", Variant: ButtonVariant.Ghost)
                            .Sends(new CloseTeamInviteModalSignal())
                            .WithSize(ControlSize.Sm),
                        new Button("btn:team-invite-submit", "Send invite", Variant: ButtonVariant.Primary, Icon: "send")
                            .Sends(new SubmitTeamInviteSignal())
                            .WithSize(ControlSize.Sm)))));
        }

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
