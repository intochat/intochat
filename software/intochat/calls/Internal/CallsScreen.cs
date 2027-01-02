using System.Globalization;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Compute;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Calls.Internal;

[GenerateSerializer, Alias("calls.ui-transcript-entry")]
internal sealed record CallScreenTranscriptEntry(
    [property: Id(0)] string Speaker,
    [property: Id(1)] string Text,
    [property: Id(2)] string TimeLabel);

[GenerateSerializer, Alias("calls.screen-state")]
internal sealed record CallsScreenState(
    [property: Id(0)] string ActiveRoomId = "",
    [property: Id(1)] string Status = "Ready",
    [property: Id(2)] bool MicMuted = false,
    [property: Id(3)] bool CameraOff = true,
    [property: Id(4)] bool ScreenSharing = false,
    [property: Id(5)] bool Recording = false,
    [property: Id(6)] bool DevicePickerOpen = false,
    [property: Id(7)] string SelectedMic = "System Default",
    [property: Id(8)] string SelectedSpeaker = "System Default",
    [property: Id(9)] bool LiveTranscriptionEnabled = true,
    [property: Id(10)] string DraftRoomId = "",
    [property: Id(11)] CallScreenTranscriptEntry[]? TranscriptLines = null,
    [property: Id(12)] string? StatusBanner = null)
{
    [Id(13)] public string TransportMode { get; init; } = "direct_voice";
    [Id(14)] public long MlsEpoch { get; init; } = 1;
    [Id(15)] public string SasFingerprint { get; init; } = "";
    [Id(16)] public bool SFrameInspectorOpen { get; init; } = false;
    [Id(17)] public string SelectedCamera { get; init; } = "System Default";

    public CallsScreenState()
        : this(
            "",
            "Ready",
            false,
            true,
            false,
            false,
            false,
            "System Default",
            "System Default",
            true,
            "",
            null,
            null)
    { }
}

[Signal("calls.screen.start-assistant")]
public sealed record CallsStartAssistantCall : Signal;

[Signal("calls.screen.join")]
public sealed record CallsScreenJoinRoom(string? Value = null) : Signal;

[Signal("calls.screen.set-room-draft")]
public sealed record CallsSetRoomDraft(string? Value = null) : Signal;

[Signal("calls.screen.toggle-device-picker")]
public sealed record CallsToggleDevicePicker : Signal;

[Signal("calls.screen.toggle-mute")]
public sealed record CallsToggleMute : Signal;

[Signal("calls.screen.select-mic")]
public sealed record CallsSelectMic(string? Value = null) : Signal;

[Signal("calls.screen.select-speaker")]
public sealed record CallsSelectSpeaker(string? Value = null) : Signal;

[Signal("calls.screen.select-camera")]
public sealed record CallsSelectCamera(string? Value = null) : Signal;

[Signal("calls.screen.toggle-camera")]
public sealed record CallsToggleCamera : Signal;

[Signal("calls.screen.toggle-share")]
public sealed record CallsToggleScreenShare : Signal;

[Signal("calls.screen.toggle-record")]
public sealed record CallsToggleRecord : Signal;

[Signal("calls.screen.copy-link")]
public sealed record CallsCopyLink : Signal;

[Signal("calls.screen.leave")]
public sealed record CallsLeaveRoom : Signal;

[Signal("calls.screen.barge-in")]
public sealed record CallsInterruptAssistant : Signal;

[Signal("calls.screen.toggle-transcription")]
public sealed record CallsToggleTranscription : Signal;

[Signal("calls.screen.set-utterance")]
public sealed record CallsSetUtterance(string? Value = null) : Signal;

[Signal("calls.screen.append-utterance")]
public sealed record CallsAppendUtterance(string? Value = null) : Signal;

[Signal("calls.screen.sync-media")]
public sealed record CallsSyncMediaState(string? Value = null) : Signal;

[Signal("calls.screen.sync-devices")]
public sealed record CallsSyncDevices(string? Value = null) : Signal;

[GenerateSerializer, Alias("calls.screen.toggle-sframe"), Signal("calls.screen.toggle-sframe")]
public sealed record CallsToggleSFrameInspector : Signal;

[GenerateSerializer, Alias("calls.screen.rotate-sframe"), Signal("calls.screen.rotate-sframe")]
public sealed record CallsRotateSFrameEpoch : Signal;

[GenerateSerializer, Alias("calls.screen.switch-transport"), Signal("calls.screen.switch-transport")]
public sealed record CallsSwitchTransportMode([property: Id(0)] string? Mode = null) : Signal;

internal sealed record CallsMediaSyncPayload(
    string? Phase = null,
    string? AgentPhase = null,
    string? Engine = null,
    string? Error = null,
    string[]? Participants = null,
    string? QuotaCode = null,
    string? Fallback = null,
    double? UtilizationRatio = null,
    string? ResetAt = null,
    string? PeriodKey = null);

internal sealed record CallsDevicesSyncPayload(
    string[]? Mics = null,
    string[]? Speakers = null,
    string[]? Cameras = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CallsScreenState))]
[JsonSerializable(typeof(CallScreenTranscriptEntry))]
[JsonSerializable(typeof(CallsMediaSyncPayload))]
[JsonSerializable(typeof(CallsDevicesSyncPayload))]
internal sealed partial class CallsScreenJsonContext : JsonSerializerContext;

[GrainType("app.calls")]
[OwnerSurface]
[Screen("app.calls", Title = "Calls", Icon = "phone", Category = "Communication", Dock = 2, Role = WindowRole.Studio)]
internal sealed class CallsScreen(
    [PersistentState("calls-screen-v6", "brain-state")] IPersistentState<CallsScreenState> state,
    MlsSFrameKeyProvider? sframe = null)
    : Screen<CallsScreenState>(state), ICallsScreen
{
    private static readonly CallScreenTranscriptEntry[] DefaultTranscript = [];

    private string _phase = "idle";
    private string _agentPhase = "listening";
    private string _activeEngine = "";
    private string? _liveError;
    private ComputeQuotaNotice? _liveQuota;
    private string[] _remoteParticipants = [];
    private string[] _availableMics = ["System Default"];
    private string[] _availableSpeakers = ["System Default"];
    private string[] _availableCameras = ["System Default"];
    private const string AssistantDisplayName = "Ino";

    static CallsScreen()
    {
        RuntimeProtocol.Register(CallsScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<CallsScreen>(
        "calls",
        "1.8.0",
        description: "Cross-platform voice-to-voice Assistant calls and E2EE group audio/video rooms with live transcription to Brain Memory.",
        operations:
        [
            new("open", "Open Calls Studio."),
        ]);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        _phase = "idle";
        _agentPhase = "listening";
        _activeEngine = "";
        _liveError = null;
        _liveQuota = null;
        _remoteParticipants = [];
        if (!string.IsNullOrWhiteSpace(State.ActiveRoomId))
        {
            await ShowEphemeral(State with { ActiveRoomId = "", Status = "Ready", StatusBanner = null, DevicePickerOpen = false });
        }
    }

    public View Render() => Preview(State);

    protected override View Render(CallsScreenState s)
    {
        var inCall = !string.IsNullOrWhiteSpace(s.ActiveRoomId) || _phase is "connecting" or "live";
        var isSfu = string.Equals(s.TransportMode, "livekit_sframe", StringComparison.OrdinalIgnoreCase);
        var transportLabel = isSfu
            ? "SFU Zero-Knowledge"
            : string.Equals(s.TransportMode, "p2p_webrtc", StringComparison.OrdinalIgnoreCase)
                ? "P2P Direct"
                : "Direct Voice";

        var roomTitle = !inCall
            ? "Calls"
            : string.Equals(s.ActiveRoomId, "assistant", StringComparison.OrdinalIgnoreCase)
                ? $"Voice Call · {AssistantDisplayName}"
                : $"Room · {s.ActiveRoomId}";

        var statusKind = _liveError is not null
            ? StatusKind.Error
            : !inCall
                ? StatusKind.Idle
                : _phase == "connecting" || _agentPhase == "thinking"
                    ? StatusKind.Working
                    : StatusKind.Done;

        var statusLabel = _liveError is not null
            ? "Attention"
            : !inCall
                ? "Ready"
                : _phase == "connecting"
                    ? "Connecting"
                    : _agentPhase switch
                    {
                        "thinking" => $"{AssistantDisplayName} Thinking",
                        "speaking" => $"{AssistantDisplayName} Speaking",
                        _ => "Live",
                    };

        var sframeBody = Layout.VStack(
            Space.Sm,
            new Text("Media frames are encrypted end-to-end with AES-256-GCM SFrame keys derived from the active OpenMLS group epoch."),
            new PropertyGrid(
                "grid:sframe-details",
                [
                    new PropertyGridRow("OpenMLS Epoch", $"#{s.MlsEpoch}"),
                    new PropertyGridRow("SAS Fingerprint", string.IsNullOrWhiteSpace(s.SasFingerprint) ? "Pending handshake" : s.SasFingerprint, Copyable: !string.IsNullOrWhiteSpace(s.SasFingerprint)),
                    new PropertyGridRow("Transport Mode", transportLabel),
                ]),
            Layout.HStack(
                Space.Sm,
                new Button("btn:rotate-sframe-key", "Rotate Epoch Key", Command: Sends(new CallsRotateSFrameEpoch()), Icon: "refresh-cw", Variant: ButtonVariant.Secondary),
                new Button("btn:switch-call-transport", isSfu ? "Use P2P Direct" : "Use SFU Zero-Knowledge", Command: Sends(new CallsSwitchTransportMode()), Icon: "shield", Variant: ButtonVariant.Ghost)));

        var sframePopover = new Popover(
            "popover:sframe-inspector",
            Anchor: new Button("btn:sframe-verified", "E2EE", Command: Sends(new CallsToggleSFrameInspector()), Icon: "lock", Variant: ButtonVariant.Ghost),
            Content: sframeBody,
            Open: s.SFrameInspectorOpen,
            Placement: "below",
            Title: "End-to-End SFrame Verification",
            OnDismiss: Sends(new CallsToggleSFrameInspector()));

        var topBar = new Row(
            [
                Layout.HStack(
                    Space.Sm,
                    new Heading(roomTitle, Level: 3),
                    new StatusPill(statusKind, statusLabel)),
                Layout.HStack(
                    Space.Xs,
                    new Badge(transportLabel, "info"),
                    sframePopover),
            ])
        {
            Gap = Space.Sm,
            Padding = Space.Md,
            Justify = "between",
        };

        var micOptions = _availableMics
            .Append(s.SelectedMic)
            .Where(static m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(static m => new ComboBoxOption(m, m))
            .ToArray();

        var speakerOptions = _availableSpeakers
            .Append(s.SelectedSpeaker)
            .Where(static sp => !string.IsNullOrWhiteSpace(sp))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(static sp => new ComboBoxOption(sp, sp))
            .ToArray();

        var cameraOptions = _availableCameras
            .Append(s.SelectedCamera)
            .Where(static c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(static c => new ComboBoxOption(c, c))
            .ToArray();

        var devicePickerContent = Layout.VStack(
            Space.Sm,
            new Select("select:audio-mic", "Microphone", s.SelectedMic, micOptions, Sends(new CallsSelectMic())),
            new Select("select:audio-speaker", "Speaker", s.SelectedSpeaker, speakerOptions, Sends(new CallsSelectSpeaker())),
            new Select("select:video-camera", "Camera", s.SelectedCamera, cameraOptions, Sends(new CallsSelectCamera())),
            new Button(
                "btn:toggle-mute",
                s.MicMuted ? "Unmute Microphone" : "Mute Microphone",
                Command: Sends(new CallsToggleMute()),
                Icon: s.MicMuted ? "mic" : "mic-off",
                Variant: ButtonVariant.Secondary));

        Node stageCenter;
        if (!inCall)
        {
            var lobbyItems = new List<Node>();
            if (!string.IsNullOrWhiteSpace(_liveError))
            {
                lobbyItems.Add(RenderCallErrorBanner("calls-lobby", s));
            }

            var preCallDevicesTrigger = new Popover(
                "popover:audio-devices",
                Anchor: new Button("btn:lobby-devices", "Audio & Camera Devices", Command: Sends(new CallsToggleDevicePicker()), Icon: "sliders-horizontal", Variant: ButtonVariant.Secondary),
                Content: devicePickerContent,
                Open: s.DevicePickerOpen,
                Placement: "below",
                Title: "Audio & Camera Devices",
                OnDismiss: Sends(new CallsToggleDevicePicker()));

            lobbyItems.Add(new Panel(
                "panel:calls-lobby",
                [
                    Layout.VStack(
                        Space.Lg,
                        new Row(
                            [
                                new Lottie(
                                    "lottie:calls-hero-ino",
                                    "assets/lottie/mascots/ino/ino.lottie",
                                    StateMarker: "idle",
                                    Width: 64,
                                    Height: 64,
                                    AdaptThemeColors: true,
                                    FallbackIcon: "sparkles",
                                    SemanticsLabel: $"{AssistantDisplayName} voice ready"),
                                new Column(
                                    [
                                        new Heading($"Voice Call with {AssistantDisplayName}", Level: 2),
                                        new Text("Full-duplex PersonaPlex voice conversation or end-to-end encrypted group audio and video room.") { Tone = "muted" },
                                    ])
                                {
                                    Gap = Space.Xs,
                                    Align = "start",
                                },
                            ])
                        {
                            Gap = Space.Md,
                            Extents = [0, 1],
                        },
                        new Panel(
                            "panel:calls-device-summary",
                            [
                                new Row(
                                    [
                                        new Column(
                                            [
                                                new Text("ACTIVE AUDIO HARDWARE") { Role = "overline" },
                                                new Text($"Mic: {s.SelectedMic}  ·  Speaker: {s.SelectedSpeaker}") { Tone = "muted" },
                                            ])
                                        {
                                            Gap = Space.Xs,
                                            Align = "start",
                                        },
                                        preCallDevicesTrigger,
                                    ])
                                {
                                    Gap = Space.Sm,
                                    Extents = [1, 0],
                                },
                            ],
                            Surface: "subtle",
                            Padding: 12),
                        Layout.HStack(
                            Space.Sm,
                            new Button("btn:call-assistant", $"Call {AssistantDisplayName}", Command: Sends(new CallsStartAssistantCall()), Icon: "phone", Variant: ButtonVariant.Primary),
                            new HyperlinkPill("link:ai-settings", "Configure AI & Voice", AppIcon: "settings", BrandAsset: null, Intent: new Intent(IntentKind.OpenSettings, "voice"))),
                        new Divider("Or join a group room"),
                        new Row(
                            [
                                new TextBox("textbox:room-id", "Room or Invite", Value: s.DraftRoomId, Placeholder: "Enter room name or invite code...", LiveChange: true).Sends(new CallsSetRoomDraft()),
                                new Button("btn:join-room", "Join Room", Command: Sends(new CallsScreenJoinRoom(string.IsNullOrWhiteSpace(s.DraftRoomId) ? "huddle" : s.DraftRoomId)), Icon: "users", Variant: ButtonVariant.Secondary),
                            ])
                        {
                            Gap = Space.Sm,
                            Extents = [1, 0],
                        }),
                ],
                Padding: 24));

            stageCenter = new ScrollViewer(
                "scroll:calls-lobby",
                new Column(lobbyItems) { Gap = Space.Md, MaxWidth = 720, Align = "center" },
                MaxContentWidth: 740,
                Padding: Space.Lg);
        }
        else
        {
            var agentLottieMarker = _agentPhase switch
            {
                "speaking" => "speaking",
                "thinking" => "thinking",
                _ => "idle",
            };

            Node[] interruptActions = _agentPhase == "speaking"
                ? [new Button("btn:interrupt-assistant", "Interrupt", Command: Sends(new CallsInterruptAssistant()), Icon: "hand", Variant: ButtonVariant.Secondary)]
                : [];

            var heroAgentCard = new Panel(
                "tile:assistant",
                [
                    Layout.VStack(
                        Space.Md,
                        new Row(
                            [
                                new Lottie(
                                    "lottie:calls-ino-live",
                                    "assets/lottie/mascots/ino/ino.lottie",
                                    StateMarker: agentLottieMarker,
                                    Width: 72,
                                    Height: 72,
                                    AdaptThemeColors: true,
                                    FallbackIcon: "sparkles",
                                    SemanticsLabel: $"{AssistantDisplayName} voice status"),
                                new Column(
                                    [
                                        Layout.HStack(
                                            Space.Xs,
                                            new Badge(AssistantDisplayName, "info"),
                                            new Badge(
                                                _agentPhase switch
                                                {
                                                    "thinking" => "Thinking",
                                                    "speaking" => "Speaking",
                                                    _ => "Listening",
                                                },
                                                _agentPhase == "speaking" ? "accent" : "success")),
                                        new Heading(AssistantDisplayName, Level: 2),
                                        new Text(
                                            string.IsNullOrWhiteSpace(_activeEngine)
                                                ? (s.LiveTranscriptionEnabled ? "Full-duplex voice · Live captions to Brain Memory" : "Full-duplex voice")
                                                : _activeEngine)
                                        {
                                            Tone = "muted",
                                        },
                                    ])
                                {
                                    Gap = Space.Xs,
                                    Align = "start",
                                },
                                .. interruptActions,
                            ])
                        {
                            Gap = Space.Md,
                            Extents = interruptActions.Length > 0 ? [0, 1, 0] : [0, 1],
                        }),
                ],
                Padding: 24);

            var secondaryTiles = new List<Node>
            {
                new Panel(
                    "tile:you",
                    [
                        Layout.VStack(
                            Space.Xs,
                            Layout.HStack(
                                Space.Xs,
                                new Badge("You", "accent"),
                                new Badge(s.MicMuted ? "Muted" : "Mic Live", s.MicMuted ? "warning" : "success")),
                            new Heading("You", Level: 3),
                            new Text($"Mic: {s.SelectedMic} · Speaker: {s.SelectedSpeaker}") { Tone = "muted" },
                            new Text(s.CameraOff ? "Camera off" : $"Camera: {s.SelectedCamera}") { Tone = "muted" }),
                    ],
                    Surface: "subtle",
                    Padding: 16),
            };

            foreach (var participant in _remoteParticipants)
            {
                if (string.IsNullOrWhiteSpace(participant)) { continue; }
                secondaryTiles.Add(new Panel(
                    $"tile:peer:{participant}",
                    [
                        Layout.VStack(
                            Space.Xs,
                            new Badge("Participant", "neutral"),
                            new Heading(participant, Level: 3),
                            new Text("Connected") { Tone = "muted" }),
                    ],
                    Surface: "subtle",
                    Padding: 16));
            }

            var stageChildren = new List<Node>();
            if (!string.IsNullOrWhiteSpace(_liveError))
            {
                stageChildren.Add(RenderCallErrorBanner("calls-live", s));
            }
            else if (!string.IsNullOrWhiteSpace(s.StatusBanner))
            {
                stageChildren.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
            }

            stageChildren.Add(heroAgentCard);
            stageChildren.Add(secondaryTiles.Count > 1 ? new Grid(2, secondaryTiles, Gap: 12) : secondaryTiles[0]);
            stageCenter = new ScrollViewer(
                "scroll:calls-stage",
                new Column(stageChildren) { Gap = Space.Md, MaxWidth = 820, Align = "center" },
                MaxContentWidth: 840,
                Padding: Space.Lg);
        }

        var dock = new CallDock(
            "dock:calls",
            [
                new CallDockAction("btn:mic", s.MicMuted ? "mic-off" : "mic", s.MicMuted ? "Unmute Microphone" : "Mute Microphone", Label: s.MicMuted ? "Unmute" : "Mute", Tone: s.MicMuted ? "danger" : "neutral", Command: Sends(new CallsToggleMute())),
                new CallDockAction("btn:devices", "sliders-horizontal", "Switch Microphone, Speaker, or Camera", Label: "Devices", Tone: s.DevicePickerOpen ? "accent" : "neutral", Command: Sends(new CallsToggleDevicePicker())),
                new CallDockAction("btn:video", s.CameraOff ? "video-off" : "video", s.CameraOff ? "Turn Camera On" : "Turn Camera Off", Label: null, Tone: s.CameraOff ? "neutral" : "accent", Command: Sends(new CallsToggleCamera())),
                new CallDockAction("btn:share", "monitor-up", s.ScreenSharing ? "Stop Sharing" : "Share Screen", Label: null, Tone: s.ScreenSharing ? "accent" : "neutral", Command: Sends(new CallsToggleScreenShare())),
                new CallDockAction("btn:record", "disc", s.Recording ? "Stop Recording" : "Record Call", Label: null, Tone: s.Recording ? "danger" : "neutral", Command: Sends(new CallsToggleRecord())),
                new CallDockAction("btn:copy-link", "link-2", "Copy Invite Link", Label: "Copy Link", Command: Sends(new CallsCopyLink())),
                new CallDockAction("btn:end", "phone-off", "End Call", Label: "End Call", Tone: "danger", Command: Sends(new CallsLeaveRoom())),
            ]);

        var dockWithPopover = new Column(
            [
                new Popover(
                    "popover:audio-devices",
                    Anchor: dock,
                    Content: devicePickerContent,
                    Open: s.DevicePickerOpen,
                    Placement: "above-center",
                    Title: "Audio & Camera Devices",
                    OnDismiss: Sends(new CallsToggleDevicePicker())),
            ])
        {
            Padding = Space.Md,
            Align = "center",
        };

        var leadingPane = new DockPanel(
            "calls:stage-dock",
            Center: stageCenter,
            Top: topBar,
            Bottom: inCall ? dockWithPopover : null);

        var lines = s.TranscriptLines is { Length: > 0 } existing ? existing : DefaultTranscript;
        var transcriptHeader = new Column(
            [
                new Row(
                    [
                        new Text("LIVE TRANSCRIPTION -> MEMORY") { Role = "overline" },
                        new Toggle("toggle:live-transcription", "Index to Brain Memory", s.LiveTranscriptionEnabled, Sends(new CallsToggleTranscription())),
                    ])
                {
                    Gap = Space.Sm,
                    Justify = "between",
                },
                new StatusPill(
                    !s.LiveTranscriptionEnabled
                        ? StatusKind.Idle
                        : inCall
                            ? StatusKind.Done
                            : StatusKind.Idle,
                    !s.LiveTranscriptionEnabled
                        ? "Paused"
                        : inCall
                            ? "Live · Indexing to Brain Memory"
                            : "Ready · Auto-indexes on call"),
            ])
        {
            Gap = Space.Xs,
            Padding = Space.Md,
        };

        var transcriptItems = new List<Node>();
        if (lines.Length == 0)
        {
            transcriptItems.Add(new Text(inCall
                ? $"Listening for speech... Captions from you and {AssistantDisplayName} will appear here."
                : $"Start a voice call with {AssistantDisplayName} to stream real-time captions into Brain Memory.")
            { Tone = "muted" });
        }
        else
        {
            foreach (var entry in lines)
            {
                transcriptItems.Add(new Panel(
                    $"tx:{entry.TimeLabel}:{entry.Speaker}:{entry.Text.GetHashCode()}",
                    [
                        Layout.VStack(
                            Space.Xs,
                            Layout.HStack(
                                Space.Xs,
                                new Badge(entry.Speaker, string.Equals(entry.Speaker, AssistantDisplayName, StringComparison.OrdinalIgnoreCase) || string.Equals(entry.Speaker, "Assistant", StringComparison.OrdinalIgnoreCase) ? "success" : "info"),
                                new Text(entry.TimeLabel) { Tone = "muted", Tabular = true }),
                            new Text(entry.Text)),
                    ],
                    Surface: "subtle",
                    Padding: 12));
            }
        }

        var trailingPane = new DockPanel(
            "panel:live-transcript",
            Top: transcriptHeader,
            Center: new ScrollViewer("scroll:live-transcript", Layout.VStack(Space.Sm, [.. transcriptItems]), Padding: Space.Md));

        return new View(
            "Calls",
            new SplitPane(
                Leading: leadingPane,
                Trailing: trailingPane,
                Ratio: 0.70,
                LeadingExtent: 0,
                ShellFrame: true));
    }

    [On]
    public async Task On(CallsStartAssistantCall msg)
    {
        _ = msg;
        _phase = "connecting";
        _agentPhase = "listening";
        _liveError = null;
        _liveQuota = null;
        _remoteParticipants = [];
        IntoChatTelemetry.CallsActiveRooms.Add(1, new KeyValuePair<string, object?>("room", "assistant"));
        if (IsAttached)
        {
            var room = ResolveContract<ICallRoom>(ICallRoom.IdOf(Id.Brain, "assistant"));
            await room.ConfigureAsync("main", includeIno: true, CallMediaKind.Audio);
        }

        await ShowEphemeral(State with
        {
            ActiveRoomId = "assistant",
            Status = "Connecting",
            StatusBanner = null,
            TransportMode = "direct_voice",
        });
    }

    [On]
    public Task On(CallsSetRoomDraft msg)
        => ShowEphemeral(State with { DraftRoomId = msg.Value ?? string.Empty });

    [On]
    public async Task On(CallsScreenJoinRoom msg)
    {
        var roomId = string.IsNullOrWhiteSpace(msg.Value) ? State.DraftRoomId.Trim() : msg.Value.Trim();
        if (string.IsNullOrWhiteSpace(roomId)) { roomId = "huddle"; }
        _phase = "connecting";
        _liveError = null;
        _liveQuota = null;
        IntoChatTelemetry.CallsActiveRooms.Add(1, new KeyValuePair<string, object?>("room", roomId));
        if (IsAttached)
        {
            var room = ResolveContract<ICallRoom>(ICallRoom.IdOf(Id.Brain, roomId));
            _ = await room.JoinAsync(roomId, Id.Brain.Value, "You", isHuman: true, includeIno: true);
        }

        await Show(State with
        {
            ActiveRoomId = roomId,
            DraftRoomId = roomId,
            Status = $"Connected · {roomId}",
            StatusBanner = $"Joined room '{roomId}'.",
        });
    }

    [On]
    public Task On(CallsToggleDevicePicker _)
        => ShowEphemeral(State with { DevicePickerOpen = !State.DevicePickerOpen });

    [On]
    public Task On(CallsToggleMute _)
        => ShowEphemeral(State with { MicMuted = !State.MicMuted, StatusBanner = null });

    [On]
    public Task On(CallsSelectMic msg)
        => Show(State with { SelectedMic = string.IsNullOrWhiteSpace(msg.Value) ? State.SelectedMic : msg.Value.Trim() });

    [On]
    public Task On(CallsSelectSpeaker msg)
        => Show(State with { SelectedSpeaker = string.IsNullOrWhiteSpace(msg.Value) ? State.SelectedSpeaker : msg.Value.Trim() });

    [On]
    public Task On(CallsSelectCamera msg)
        => Show(State with { SelectedCamera = string.IsNullOrWhiteSpace(msg.Value) ? State.SelectedCamera : msg.Value.Trim() });

    [On]
    public Task On(CallsToggleCamera _)
        => ShowEphemeral(State with { CameraOff = !State.CameraOff, StatusBanner = null });

    [On]
    public Task On(CallsToggleScreenShare _)
        => ShowEphemeral(State with { ScreenSharing = !State.ScreenSharing, StatusBanner = null });

    [On]
    public Task On(CallsToggleRecord _)
        => ShowEphemeral(State with { Recording = !State.Recording, StatusBanner = null });

    [On]
    public Task On(CallsCopyLink _)
    {
        var roomId = string.IsNullOrWhiteSpace(State.ActiveRoomId) ? "huddle" : State.ActiveRoomId;
        return ShowEphemeral(State with { StatusBanner = $"Invite link ready: intochat://call/{roomId}" });
    }

    [On]
    public async Task On(CallsLeaveRoom _)
    {
        var prevRoom = State.ActiveRoomId;
        _phase = "idle";
        _agentPhase = "listening";
        _activeEngine = "";
        _liveError = null;
        _liveQuota = null;
        _remoteParticipants = [];
        if (IsAttached && !string.IsNullOrWhiteSpace(prevRoom))
        {
            var room = ResolveContract<ICallRoom>(ICallRoom.IdOf(Id.Brain, prevRoom));
            await room.LeaveAsync(Id.Brain.Value);
        }

        await ShowEphemeral(State with { ActiveRoomId = "", Status = "Ready", ScreenSharing = false, Recording = false, CameraOff = true, StatusBanner = null });
    }

    [On]
    public Task On(CallsInterruptAssistant _)
    {
        _agentPhase = "listening";
        return ShowEphemeral(State);
    }

    [On]
    public Task On(CallsToggleTranscription _)
        => Show(State with
        {
            LiveTranscriptionEnabled = !State.LiveTranscriptionEnabled,
            StatusBanner = null,
        });

    [On]
    public Task On(CallsSetUtterance msg)
        => ShowEphemeral(State with { DraftRoomId = msg.Value ?? string.Empty });

    [On]
    public async Task On(CallsAppendUtterance msg)
    {
        var raw = msg.Value?.Trim();
        if (string.IsNullOrWhiteSpace(raw)) { return; }

        var speaker = "You";
        var text = raw;
        var sep = raw.IndexOf('|', StringComparison.Ordinal);
        if (sep > 0 && sep < 24)
        {
            speaker = raw[..sep].Trim();
            text = raw[(sep + 1)..].Trim();
        }

        if (string.IsNullOrWhiteSpace(text)) { return; }

        var now = Clock.GetUtcNow();
        var roomId = string.IsNullOrWhiteSpace(State.ActiveRoomId) ? "assistant" : State.ActiveRoomId;
        var existing = State.TranscriptLines is { Length: > 0 } stored ? stored : DefaultTranscript;
        var updated = existing
            .Append(new CallScreenTranscriptEntry(speaker, text, now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)))
            .TakeLast(100)
            .ToArray();

        if (State.LiveTranscriptionEnabled)
        {
            IntoChatTelemetry.CallsTranscriptSegments.Add(1, new KeyValuePair<string, object?>("room", roomId));
            var uri = $"storage://local/calls/{roomId}/transcript.md";
            var episode = new EpisodeCaptured(
                IntoChat.Sdk.Memory.MemoryScope.Brain,
                "intochat/calls",
                uri,
                $"Call · {roomId}",
                $"{speaker}: {text}",
                [new StorageRef(new StorageUri(uri), MediaType: "text/markdown")],
                now);
            await Show(State with { TranscriptLines = updated }, episode);
            if (Services.GetService<IGrainSignalSink>() is { } sink)
            {
                await sink.PublishAsync(Id, episode, ephemeral: false);
            }
            return;
        }

        await Show(State with { TranscriptLines = updated });
    }

    [On]
    public Task On(CallsSyncMediaState msg)
    {
        if (string.IsNullOrWhiteSpace(msg.Value)) { return Task.CompletedTask; }
        try
        {
            var payload = JsonSerializer.Deserialize(msg.Value, CallsScreenJsonContext.Default.CallsMediaSyncPayload);
            if (payload is null) { return Task.CompletedTask; }
            if (!string.IsNullOrWhiteSpace(payload.Phase)) { _phase = payload.Phase.Trim(); }
            if (!string.IsNullOrWhiteSpace(payload.AgentPhase)) { _agentPhase = payload.AgentPhase.Trim(); }
            if (payload.Engine is not null) { _activeEngine = payload.Engine.Trim(); }
            ApplySyncedError(payload);
            if (payload.Participants is not null) { _remoteParticipants = payload.Participants; }
            if (_phase == "idle")
            {
                return ShowEphemeral(State with { ActiveRoomId = "", Status = "Ready" });
            }

            return ShowEphemeral(State with { Status = _phase == "live" ? "Live" : _phase });
        }
        catch (JsonException)
        {
            return Task.CompletedTask;
        }
    }

    [On]
    public Task On(CallsSyncDevices msg)
    {
        if (string.IsNullOrWhiteSpace(msg.Value)) { return Task.CompletedTask; }
        try
        {
            var payload = JsonSerializer.Deserialize(msg.Value, CallsScreenJsonContext.Default.CallsDevicesSyncPayload);
            if (payload is null) { return Task.CompletedTask; }
            if (payload.Mics is { Length: > 0 }) { _availableMics = payload.Mics; }
            if (payload.Speakers is { Length: > 0 }) { _availableSpeakers = payload.Speakers; }
            if (payload.Cameras is { Length: > 0 }) { _availableCameras = payload.Cameras; }
            return ShowEphemeral(State);
        }
        catch (JsonException)
        {
            return Task.CompletedTask;
        }
    }

    [On]
    public Task On(CallsToggleSFrameInspector _)
        => ShowEphemeral(State with { SFrameInspectorOpen = !State.SFrameInspectorOpen });

    [On]
    public Task On(CallsRotateSFrameEpoch _)
    {
        var nextEpoch = State.MlsEpoch + 1;
        var roomId = string.IsNullOrWhiteSpace(State.ActiveRoomId) ? "huddle" : State.ActiveRoomId;
        var nextSas = State.SasFingerprint;
        if (sframe is not null)
        {
            var snap = sframe.RotateEpochKey(Id.Brain.Value, $"call:{roomId}", nextEpoch);
            nextSas = snap.SasFingerprint;
        }
        else
        {
            IntoChatTelemetry.CallsSFrameKeyRotations.Add(1, new KeyValuePair<string, object?>("group", roomId));
        }

        return Show(State with
        {
            MlsEpoch = nextEpoch,
            SasFingerprint = nextSas,
            StatusBanner = $"Rotated SFrame media key to OpenMLS Epoch #{nextEpoch}.",
        });
    }

    [On]
    public Task On(CallsSwitchTransportMode msg)
    {
        var nextMode = !string.IsNullOrWhiteSpace(msg.Mode)
            ? msg.Mode.Trim()
            : string.Equals(State.TransportMode, "livekit_sframe", StringComparison.OrdinalIgnoreCase)
                ? "p2p_webrtc"
                : "livekit_sframe";

        IntoChatTelemetry.CallsTransportMode.Add(1, new KeyValuePair<string, object?>("mode", nextMode));
        return Show(State with
        {
            TransportMode = nextMode,
            StatusBanner = null,
        });
    }

    private void ApplySyncedError(CallsMediaSyncPayload payload)
    {
        var hasStructuredQuota = !string.IsNullOrWhiteSpace(payload.QuotaCode)
            || string.Equals(payload.Fallback, "byo_key", StringComparison.OrdinalIgnoreCase);

        if (hasStructuredQuota)
        {
            var code = payload.QuotaCode?.Trim() ?? "quota_exceeded";
            var isWarning = string.Equals(code, "soft-80", StringComparison.OrdinalIgnoreCase);
            var isLocalBudget = string.Equals(code, "budget_exceeded", StringComparison.OrdinalIgnoreCase);
            DateTimeOffset? resetAt = DateTimeOffset.TryParse(
                payload.ResetAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsedReset)
                ? parsedReset
                : null;

            _liveQuota = new ComputeQuotaNotice(
                Severity: isWarning ? ComputeQuotaSeverity.SoftWarning : ComputeQuotaSeverity.HardStop,
                Source: isLocalBudget ? ComputeQuotaSource.LocalMonthlyBudget : ComputeQuotaSource.CloudAllowance,
                UtilizationRatio: payload.UtilizationRatio ?? (isWarning ? ComputeQuotaNotice.SoftWarningThreshold : ComputeQuotaNotice.HardStopThreshold),
                ResetAt: resetAt ?? ComputeQuotaParser.TryDeriveResetAt(payload.PeriodKey),
                PeriodKey: string.IsNullOrWhiteSpace(payload.PeriodKey) ? null : payload.PeriodKey.Trim(),
                Fallback: string.IsNullOrWhiteSpace(payload.Fallback) ? "byo_key" : payload.Fallback.Trim(),
                ErrorCode: code);
            _liveError = ComputeQuotaParser.FormatUserMessage(_liveQuota);
            return;
        }

        if (!string.IsNullOrWhiteSpace(payload.Error)
            && ComputeQuotaParser.TryParseErrorText(payload.Error, out var parsedNotice)
            && parsedNotice is not null)
        {
            _liveQuota = parsedNotice;
            _liveError = ComputeQuotaParser.FormatUserMessage(parsedNotice);
            return;
        }

        _liveQuota = null;
        _liveError = string.IsNullOrWhiteSpace(payload.Error) ? null : payload.Error.Trim();
    }

    private Node RenderCallErrorBanner(string keyPrefix, CallsScreenState s)
    {
        if (_liveQuota is { } quota)
        {
            var retryCommand = string.IsNullOrWhiteSpace(s.ActiveRoomId)
                || string.Equals(s.ActiveRoomId, "assistant", StringComparison.OrdinalIgnoreCase)
                ? Sends(new CallsStartAssistantCall())
                : Sends(new CallsScreenJoinRoom(s.ActiveRoomId));

            return new Panel(
                $"panel:{keyPrefix}-quota",
                [
                    Layout.VStack(
                        Space.Sm,
                        new Banner(
                            $"banner:{keyPrefix}-quota",
                            ComputeQuotaParser.FormatUserMessage(quota),
                            Tone: quota.Severity == ComputeQuotaSeverity.HardStop ? UiTone.Danger : UiTone.Warning,
                            Title: ComputeQuotaParser.FormatTitle(quota),
                            Icon: "alert-triangle"),
                        Layout.HStack(
                            Space.Xs,
                            new Button($"btn:{keyPrefix}-upgrade", "Upgrade plan", Intent: new Intent(IntentKind.OpenSettings, "ai"), Icon: "sparkles", Variant: ButtonVariant.Primary).WithSize(ControlSize.Sm),
                            new Button($"btn:{keyPrefix}-byok", "Add BYO key", Intent: new Intent(IntentKind.OpenSettings, "ai"), Icon: "key", Variant: ButtonVariant.Secondary).WithSize(ControlSize.Sm),
                            new Button($"btn:{keyPrefix}-switch-model", "Switch Model", Intent: new Intent(IntentKind.OpenSettings, "voice"), Icon: "cpu", Variant: ButtonVariant.Secondary).WithSize(ControlSize.Sm),
                            new Button($"btn:{keyPrefix}-retry", "Retry", Command: retryCommand, Icon: "refresh-cw", Variant: ButtonVariant.Ghost).WithSize(ControlSize.Sm))),
                ],
                Surface: "subtle",
                Padding: 12);
        }

        var isLobby = string.Equals(keyPrefix, "calls-lobby", StringComparison.Ordinal);
        return new Banner(
            isLobby ? "banner:calls-error" : "banner:calls-live-error",
            _liveError ?? "Voice session error.",
            Tone: UiTone.Danger,
            Title: isLobby ? "Voice call could not start" : "Voice connection notice",
            Action: new Button(
                isLobby ? "btn:voice-settings" : "btn:live-voice-settings",
                isLobby ? "Open Voice Settings" : "Voice Settings",
                Intent: new Intent(IntentKind.OpenSettings, "voice"),
                Icon: "settings",
                Variant: ButtonVariant.Secondary));
    }
}

internal sealed class CallsSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: new SoftwareId("intochat", "calls"),
        SectionTitle: "Voice & Calls",
        Icon: "phone",
        Fields:
        [
            new SettingField("LiveTranscriptionDefaultOn", "Live Transcription to Brain Memory", "bool", "Automatically index call utterances into Brain Memory."),
            new SettingField("PreferredTransport", "Call Transport", "string", "Direct mTLS Mesh or IntoChat Cloud RTC."),
        ],
        Section: SettingsSectionId.Voice);
}
