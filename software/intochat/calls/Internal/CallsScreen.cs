using System.Globalization;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.AI.Agents;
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
using IntoChat.Software.Calls.Infrastructure;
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
    [Id(17)] public string TranscriptSearchQuery { get; init; } = "";
    [Id(18)] public string ReviewCallId { get; init; } = "";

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

[GenerateSerializer, Alias("calls.screen.set-transcript-search"), Signal("calls.screen.set-transcript-search")]
public sealed record CallsSetTranscriptSearch([property: Id(0)] string? Value = null) : Signal;

[GenerateSerializer, Alias("calls.screen.open-archive"), Signal("calls.screen.open-archive")]
public sealed record CallsOpenArchivedCall([property: Id(0)] string? Value = null) : Signal;

[GenerateSerializer, Alias("calls.screen.close-review"), Signal("calls.screen.close-review")]
public sealed record CallsCloseReview : Signal;

[GenerateSerializer, Alias("calls.screen.refresh-archive"), Signal("calls.screen.refresh-archive")]
public sealed record CallsRefreshArchive : Signal;

[GenerateSerializer, Alias("calls.screen.export-transcript"), Signal("calls.screen.export-transcript")]
public sealed record CallsExportTranscript([property: Id(0)] string? Value = null) : Signal;

[GenerateSerializer, Alias("calls.screen.send-followup"), Signal("calls.screen.send-followup")]
public sealed record CallsSendFollowUp([property: Id(0)] string? Value = null) : Signal;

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
    string[]? Speakers = null);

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
    private DateTimeOffset? _callStartedAt;
    private CallArchiveItem[] _recentCalls = [];
    private CallRecordDto? _reviewCall;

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
        _callStartedAt = null;
        await LoadRecentCallsAsync();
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
                ? "Voice Call · Assistant"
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
                        "thinking" => "Assistant Thinking",
                        "speaking" => "Assistant Speaking",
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

        Node stageCenter;
        if (!inCall && _reviewCall is { } review)
        {
            stageCenter = RenderCallReviewStage(review, s);
        }
        else if (!inCall)
        {
            var lobbyItems = new List<Node>();
            if (!string.IsNullOrWhiteSpace(_liveError))
            {
                lobbyItems.Add(RenderCallErrorBanner("calls-lobby", s));
            }
            else if (!string.IsNullOrWhiteSpace(s.StatusBanner))
            {
                lobbyItems.Add(new Banner("banner:calls-lobby-status", s.StatusBanner, Tone: UiTone.Info));
            }

            lobbyItems.Add(new Panel(
                "panel:calls-lobby",
                [
                    Layout.VStack(
                        Space.Md,
                        new Heading("Voice & Group Calls", Level: 2, Subtitle: "Speak voice-to-voice with Assistant or start an E2EE group room across desktop, mobile, and web."),
                        Layout.HStack(
                            Space.Sm,
                            new Button("btn:call-assistant", "Call Assistant", Command: Sends(new CallsStartAssistantCall()), Icon: "phone", Variant: ButtonVariant.Primary),
                            new HyperlinkPill("link:ai-settings", "Configure AI & Voice", AppIcon: "settings", BrandAsset: null, Intent: new Intent(IntentKind.OpenSettings, "voice"))),
                        new Divider("Or join a group room"),
                        Layout.HStack(
                            Space.Sm,
                            new TextBox("textbox:room-id", "Room or Invite", Value: s.DraftRoomId, Placeholder: "Enter room name or invite code...", LiveChange: true).Sends(new CallsSetRoomDraft()),
                            new Button("btn:join-room", "Join Room", Command: Sends(new CallsScreenJoinRoom(string.IsNullOrWhiteSpace(s.DraftRoomId) ? "huddle" : s.DraftRoomId)), Icon: "users", Variant: ButtonVariant.Secondary))),
                ]));

            lobbyItems.Add(RenderRecentCallsPanel());

            stageCenter = new ScrollViewer(
                "scroll:calls-lobby",
                Layout.VStack(Space.Md, [.. lobbyItems]),
                MaxContentWidth: 680,
                Padding: Space.Lg);
        }
        else
        {
            var tiles = new List<Node>
            {
                new Panel(
                    "tile:you",
                    [
                        Layout.VStack(
                            Space.Sm,
                            Layout.HStack(
                                Space.Xs,
                                new Badge("You", "accent"),
                                new Badge(s.MicMuted ? "Muted" : "Mic Live", s.MicMuted ? "warning" : "success")),
                            new Heading("You", Level: 3),
                            new Text(s.CameraOff ? "Audio connected · Camera off" : "Camera active") { Tone = "muted" }),
                    ]),
                new Panel(
                    "tile:assistant",
                    [
                        Layout.VStack(
                            Space.Sm,
                            Layout.HStack(
                                Space.Xs,
                                new Badge("Assistant", "info"),
                                new Badge(
                                    _agentPhase switch
                                    {
                                        "thinking" => "Thinking",
                                        "speaking" => "Speaking",
                                        _ => "Listening",
                                    },
                                    _agentPhase == "speaking" ? "accent" : "success")),
                            new Heading("Assistant", Level: 3),
                            new Text(
                                string.IsNullOrWhiteSpace(_activeEngine)
                                    ? (s.LiveTranscriptionEnabled ? "Listening and grounding to Brain Memory" : "Listening")
                                    : _activeEngine)
                            {
                                Tone = "muted",
                            }),
                        .. _agentPhase == "speaking"
                            ? (Node[])[new Button("btn:interrupt-assistant", "Interrupt", Command: Sends(new CallsInterruptAssistant()), Icon: "hand", Variant: ButtonVariant.Secondary)]
                            : [],
                    ]),
            };

            foreach (var participant in _remoteParticipants)
            {
                if (string.IsNullOrWhiteSpace(participant)) { continue; }
                tiles.Add(new Panel(
                    $"tile:peer:{participant}",
                    [
                        Layout.VStack(
                            Space.Sm,
                            new Badge("Participant", "neutral"),
                            new Heading(participant, Level: 3),
                            new Text("Connected") { Tone = "muted" }),
                    ]));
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

            stageChildren.Add(new Grid(2, tiles, Gap: 14));
            stageCenter = new ScrollViewer(
                "scroll:calls-stage",
                Layout.VStack(Space.Md, [.. stageChildren]),
                Padding: Space.Md);
        }

        var dock = new CallDock(
            "dock:calls",
            [
                new CallDockAction("btn:mic", s.MicMuted ? "mic-off" : "mic", s.MicMuted ? "Unmute & Audio Devices" : "Microphone & Devices", Label: null, Tone: s.MicMuted ? "danger" : "neutral", Command: Sends(new CallsToggleDevicePicker())),
                new CallDockAction("btn:video", s.CameraOff ? "video-off" : "video", s.CameraOff ? "Turn Camera On" : "Turn Camera Off", Label: null, Tone: s.CameraOff ? "neutral" : "accent", Command: Sends(new CallsToggleCamera())),
                new CallDockAction("btn:share", "monitor-up", s.ScreenSharing ? "Stop Sharing" : "Share Screen", Label: null, Tone: s.ScreenSharing ? "accent" : "neutral", Command: Sends(new CallsToggleScreenShare())),
                new CallDockAction("btn:record", "disc", s.Recording ? "Stop Recording" : "Record Call", Label: null, Tone: s.Recording ? "danger" : "neutral", Command: Sends(new CallsToggleRecord())),
                new CallDockAction("btn:copy-link", "link-2", "Copy Invite Link", Label: "Copy Link", Command: Sends(new CallsCopyLink())),
                new CallDockAction("btn:end", "phone-off", "End Call", Label: "End Call", Tone: "danger", Command: Sends(new CallsLeaveRoom())),
            ]);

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

        var devicePickerContent = Layout.VStack(
            Space.Sm,
            new Select("select:audio-mic", "Microphone", s.SelectedMic, micOptions, Sends(new CallsSelectMic())),
            new Select("select:audio-speaker", "Speaker", s.SelectedSpeaker, speakerOptions, Sends(new CallsSelectSpeaker())),
            new Button("btn:toggle-mute", s.MicMuted ? "Unmute Microphone" : "Mute Microphone", Command: Sends(new CallsToggleMute()), Icon: s.MicMuted ? "mic" : "mic-off", Variant: ButtonVariant.Secondary));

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
        var searchQuery = s.TranscriptSearchQuery?.Trim() ?? string.Empty;
        var filteredLines = string.IsNullOrWhiteSpace(searchQuery)
            ? lines
            : lines.Where(l =>
                l.Text.Contains(searchQuery, StringComparison.OrdinalIgnoreCase)
                || l.Speaker.Contains(searchQuery, StringComparison.OrdinalIgnoreCase)).ToArray();

        var transcriptTitle = string.IsNullOrWhiteSpace(s.ActiveRoomId) ? "Live Call" : s.ActiveRoomId;
        var transcriptMarkdown = lines.Length > 0
            ? CallSummaryFormatter.FormatTranscriptMarkdown(
                transcriptTitle,
                lines.Select(static l => (l.TimeLabel, l.Speaker, l.Text)).ToArray())
            : string.Empty;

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
                new Row(
                    [
                        new StatusPill(
                            s.LiveTranscriptionEnabled ? StatusKind.Done : StatusKind.Idle,
                            s.LiveTranscriptionEnabled ? "Default ON · Recording" : "Paused"),
                        Layout.HStack(
                            Space.Xs,
                            new Button(
                                "btn:copy-transcript",
                                "Copy Transcript",
                                Intent: new Intent(IntentKind.Copy, transcriptMarkdown),
                                Enabled: lines.Length > 0,
                                Icon: "copy",
                                Variant: ButtonVariant.Secondary).WithSize(ControlSize.Sm),
                            new Button(
                                "btn:export-transcript",
                                "Export",
                                Command: Sends(new CallsExportTranscript()),
                                Enabled: lines.Length > 0,
                                Icon: "download",
                                Variant: ButtonVariant.Ghost).WithSize(ControlSize.Sm)),
                    ])
                {
                    Gap = Space.Sm,
                    Justify = "between",
                },
                new TextBox(
                    "textbox:transcript-search",
                    "Search captions",
                    Value: s.TranscriptSearchQuery ?? string.Empty,
                    Placeholder: "Filter captions by keyword or speaker...",
                    LiveChange: true).Sends(new CallsSetTranscriptSearch()),
            ])
        {
            Gap = Space.Xs,
            Padding = Space.Md,
        };

        var transcriptItems = new List<Node>();
        if (lines.Length == 0)
        {
            transcriptItems.Add(new Text("Start a voice call to see real-time captions indexed into Brain Memory.") { Tone = "muted" });
        }
        else if (filteredLines.Length == 0)
        {
            transcriptItems.Add(new Text($"No captions match \"{searchQuery}\".") { Tone = "muted" });
        }
        else
        {
            for (var i = 0; i < filteredLines.Length; i++)
            {
                var entry = filteredLines[i];
                var lineCopyText = $"[{entry.TimeLabel}] {entry.Speaker}: {entry.Text}";
                transcriptItems.Add(new Panel(
                    $"tx:{i}:{entry.TimeLabel}:{entry.Speaker}:{entry.Text.GetHashCode()}",
                    [
                        Layout.VStack(
                            Space.Xs,
                            new Row(
                                [
                                    Layout.HStack(
                                        Space.Xs,
                                        new Badge(entry.Speaker, string.Equals(entry.Speaker, "Assistant", StringComparison.OrdinalIgnoreCase) ? "success" : "info"),
                                        new Text(entry.TimeLabel) { Tone = "muted", Tabular = true }),
                                    new IconButton(
                                        $"btn:copy-caption:{i}",
                                        "copy",
                                        "Copy caption",
                                        Intent: new Intent(IntentKind.Copy, lineCopyText),
                                        Variant: ButtonVariant.Ghost),
                                ])
                            {
                                Gap = Space.Xs,
                                Justify = "between",
                            },
                            new Text(entry.Text) { Selectable = true }),
                    ],
                    Surface: "subtle",
                    Padding: 12));
            }
        }

        var trailingPane = new DockPanel(
            "panel:live-transcript",
            Top: transcriptHeader,
            Center: new ScrollViewer(
                "scroll:live-transcript",
                Layout.VStack(Space.Sm, [.. transcriptItems]),
                Padding: Space.Md,
                StickToBottom: true));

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
        _reviewCall = null;
        _callStartedAt = Clock.GetUtcNow();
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
            TranscriptLines = [],
            TranscriptSearchQuery = "",
            ReviewCallId = "",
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
        _reviewCall = null;
        _callStartedAt = Clock.GetUtcNow();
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
            TranscriptLines = [],
            TranscriptSearchQuery = "",
            ReviewCallId = "",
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
        var prevLines = State.TranscriptLines is { Length: > 0 } existing ? existing : DefaultTranscript;
        var prevParticipants = _remoteParticipants;
        var endedAt = Clock.GetUtcNow();
        var startedAt = _callStartedAt ?? endedAt.AddSeconds(-1);
        var wasVideo = !State.CameraOff;

        _phase = "idle";
        _agentPhase = "listening";
        _activeEngine = "";
        _liveError = null;
        _liveQuota = null;
        _remoteParticipants = [];
        _callStartedAt = null;

        if (IsAttached && !string.IsNullOrWhiteSpace(prevRoom))
        {
            var room = ResolveContract<ICallRoom>(ICallRoom.IdOf(Id.Brain, prevRoom));
            await room.LeaveAsync(Id.Brain.Value);
        }

        CallRecordDto? reviewRecord = null;
        if (!string.IsNullOrWhiteSpace(prevRoom))
        {
            reviewRecord = await BuildOrLoadPostCallRecordAsync(prevRoom, startedAt, endedAt, wasVideo, prevParticipants, prevLines);
            _reviewCall = reviewRecord;
            await LoadRecentCallsAsync();
        }

        await ShowEphemeral(State with
        {
            ActiveRoomId = "",
            Status = "Ready",
            ScreenSharing = false,
            Recording = false,
            CameraOff = true,
            StatusBanner = null,
            ReviewCallId = reviewRecord?.CallId ?? string.Empty,
        });
    }

    [On]
    public Task On(CallsSetTranscriptSearch msg)
        => ShowEphemeral(State with { TranscriptSearchQuery = msg.Value ?? string.Empty });

    [On]
    public async Task On(CallsOpenArchivedCall msg)
    {
        var callId = msg.Value?.Trim();
        if (string.IsNullOrWhiteSpace(callId)) { return; }

        CallRecordDto? record = null;
        if (IsAttached)
        {
            var archive = ResolveContract<ICallArchive>(ICallArchive.IdOf(Id.Brain));
            record = await archive.ReadAsync(callId);
        }
        else if (_reviewCall is not null && string.Equals(_reviewCall.CallId, callId, StringComparison.Ordinal))
        {
            record = _reviewCall;
        }

        if (record is null)
        {
            await ShowEphemeral(State with { StatusBanner = $"Archived call '{callId}' was not found." });
            return;
        }

        _reviewCall = record;
        await ShowEphemeral(State with
        {
            ReviewCallId = record.CallId,
            StatusBanner = null,
        });
    }

    [On]
    public async Task On(CallsCloseReview _)
    {
        _reviewCall = null;
        await LoadRecentCallsAsync();
        await ShowEphemeral(State with
        {
            ReviewCallId = "",
            StatusBanner = null,
        });
    }

    [On]
    public async Task On(CallsRefreshArchive _)
    {
        await LoadRecentCallsAsync();
        await ShowEphemeral(State with { StatusBanner = null });
    }

    [On]
    public async Task On(CallsExportTranscript msg)
    {
        var requestedId = msg.Value?.Trim();
        var record = !string.IsNullOrWhiteSpace(requestedId) && _reviewCall is not null && string.Equals(_reviewCall.CallId, requestedId, StringComparison.Ordinal)
            ? _reviewCall
            : string.IsNullOrWhiteSpace(State.ActiveRoomId) ? _reviewCall : null;

        string callId;
        string exportMarkdown;
        int lineCount;
        if (record is not null)
        {
            callId = record.CallId;
            lineCount = record.Transcript.Length;
            var lines = record.Transcript
                .Select(static l => (l.At.ToString("HH:mm", CultureInfo.InvariantCulture), l.Speaker, l.Text))
                .ToArray();
            exportMarkdown = CallSummaryFormatter.FormatRecordMarkdown(record)
                + "\n\n"
                + CallSummaryFormatter.FormatTranscriptMarkdown(callId, lines);
        }
        else
        {
            callId = string.IsNullOrWhiteSpace(State.ActiveRoomId) ? "live-call" : State.ActiveRoomId;
            var liveLines = State.TranscriptLines is { Length: > 0 } existing ? existing : DefaultTranscript;
            lineCount = liveLines.Length;
            exportMarkdown = CallSummaryFormatter.FormatTranscriptMarkdown(
                callId,
                liveLines.Select(static l => (l.TimeLabel, l.Speaker, l.Text)).ToArray());
        }

        var now = Clock.GetUtcNow();
        var uri = $"storage://local/calls/{callId}/transcript-export.md";
        var episode = new EpisodeCaptured(
            IntoChat.Sdk.Memory.MemoryScope.Brain,
            "intochat/calls",
            uri,
            $"Call Export · {callId}",
            exportMarkdown,
            [new StorageRef(new StorageUri(uri), MediaType: "text/markdown")],
            now);

        await ShowEphemeral(State with { StatusBanner = $"Exported transcript for '{callId}' ({lineCount} {(lineCount == 1 ? "line" : "lines")})." }, episode);
        if (Services.GetService<IGrainSignalSink>() is { } sink)
        {
            await sink.PublishAsync(Id, episode, ephemeral: false);
        }
    }

    [On]
    public async Task On(CallsSendFollowUp msg)
    {
        var record = _reviewCall;
        if (record is null && !string.IsNullOrWhiteSpace(msg.Value) && IsAttached)
        {
            var archive = ResolveContract<ICallArchive>(ICallArchive.IdOf(Id.Brain));
            record = await archive.ReadAsync(msg.Value.Trim());
        }

        if (record is null)
        {
            await ShowEphemeral(State with { StatusBanner = "No completed call selected to send follow-up." });
            return;
        }

        var markdown = CallSummaryFormatter.FormatRecordMarkdown(record);
        if (IsAttached)
        {
            var conversationId = string.IsNullOrWhiteSpace(record.ConversationId) ? ChatDefaults.MainThreadId : record.ConversationId;
            var thread = ResolveContract<IAgentTurnSink>(ChatDefaults.ThreadId(Id.Brain, conversationId));
            var replyId = await thread.BeginReplyAsync("calls");
            await thread.StreamDeltaAsync(replyId, markdown);
            await thread.CompleteReplyAsync(replyId);
        }

        await ShowEphemeral(State with { StatusBanner = "Sent follow-up notes to chat." });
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

    private Node RenderRecentCallsPanel()
    {
        var items = new List<Node>
        {
            new Row(
                [
                    new Heading("Recent Calls", Level: 3, Subtitle: "Open any archived call to review its summary, decisions, action items, and transcript."),
                    new Button("btn:refresh-archive", "Refresh", Command: Sends(new CallsRefreshArchive()), Icon: "refresh-cw", Variant: ButtonVariant.Ghost).WithSize(ControlSize.Sm),
                ])
            {
                Gap = Space.Sm,
                Justify = "between",
            },
        };

        if (_recentCalls.Length == 0)
        {
            items.Add(new Text("No archived calls yet. Completed voice and group calls appear here automatically.") { Tone = "muted" });
        }
        else
        {
            foreach (var item in _recentCalls)
            {
                var duration = CallSummaryFormatter.FormatDuration(item.EndedAt - item.StartedAt);
                var participants = item.Participants is { Length: > 0 }
                    ? string.Join(", ", item.Participants)
                    : "You";
                var dateLabel = item.EndedAt.ToString("MMM dd · HH:mm", CultureInfo.InvariantCulture);
                items.Add(new ListItem(
                    Key: $"archive:{item.CallId}",
                    Title: string.IsNullOrWhiteSpace(item.Summary) ? item.CallId : item.Summary!,
                    Subtitle: $"{dateLabel} · {duration} · {participants}",
                    Icon: string.Equals(item.Media, "video", StringComparison.OrdinalIgnoreCase) ? "video" : "phone",
                    TrailingBadge: $"{item.LineCount} {(item.LineCount == 1 ? "line" : "lines")}",
                    OnSelect: Sends(new CallsOpenArchivedCall(item.CallId))));
            }
        }

        return new Panel("panel:recent-calls", [Layout.VStack(Space.Sm, [.. items])]);
    }

    private Node RenderCallReviewStage(CallRecordDto review, CallsScreenState s)
    {
        var duration = CallSummaryFormatter.FormatDuration(review.EndedAt - review.StartedAt);
        var participants = review.Participants is { Length: > 0 }
            ? review.Participants.Select(static p => string.IsNullOrWhiteSpace(p.DisplayName) ? p.BrainId : p.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : ["You"];
        var reviewMarkdown = CallSummaryFormatter.FormatRecordMarkdown(review);
        var reviewTranscriptMarkdown = review.Transcript.Length > 0
            ? CallSummaryFormatter.FormatTranscriptMarkdown(
                review.CallId,
                review.Transcript.Select(static l => (l.At.ToString("HH:mm", CultureInfo.InvariantCulture), l.Speaker, l.Text)).ToArray())
            : string.Empty;

        var searchQuery = s.TranscriptSearchQuery?.Trim() ?? string.Empty;
        var filteredTranscript = string.IsNullOrWhiteSpace(searchQuery)
            ? review.Transcript
            : review.Transcript.Where(l =>
                l.Text.Contains(searchQuery, StringComparison.OrdinalIgnoreCase)
                || l.Speaker.Contains(searchQuery, StringComparison.OrdinalIgnoreCase)).ToArray();

        var prose = !string.IsNullOrWhiteSpace(review.SummaryProse)
            ? review.SummaryProse!
            : !string.IsNullOrWhiteSpace(review.Summary)
                ? review.Summary!
                : $"Completed call ({duration}) with {string.Join(", ", participants)}.";

        var summaryChildren = new List<Node>
        {
            new Heading("Summary", Level: 3),
            new Text(prose) { Selectable = true },
        };

        if (review.KeyDecisions is { Length: > 0 })
        {
            summaryChildren.Add(new Divider("Key Decisions"));
            foreach (var decision in review.KeyDecisions)
            {
                if (!string.IsNullOrWhiteSpace(decision))
                {
                    summaryChildren.Add(new Text($"• {decision.Trim()}") { Selectable = true });
                }
            }
        }

        if (review.ActionItems is { Length: > 0 })
        {
            summaryChildren.Add(new Divider("Action Items"));
            foreach (var action in review.ActionItems)
            {
                if (!string.IsNullOrWhiteSpace(action))
                {
                    summaryChildren.Add(Layout.HStack(
                        Space.Xs,
                        new Badge("Action", "info", Icon: "check-square"),
                        new Text(action.Trim()) { Selectable = true }));
                }
            }
        }

        if (review.ToolsUsed is { Length: > 0 })
        {
            summaryChildren.Add(new Divider("Tools Used"));
            summaryChildren.Add(Layout.HStack(
                Space.Xs,
                [.. review.ToolsUsed.Select(static t => (Node)new Badge(t, "info"))]));
        }

        var transcriptNodes = new List<Node>
        {
            new Row(
                [
                    new Heading($"Transcript ({review.Transcript.Length})", Level: 3),
                    new Button(
                        "btn:copy-review-transcript",
                        "Copy Transcript",
                        Intent: new Intent(IntentKind.Copy, reviewTranscriptMarkdown),
                        Enabled: review.Transcript.Length > 0,
                        Icon: "copy",
                        Variant: ButtonVariant.Ghost).WithSize(ControlSize.Sm),
                ])
            {
                Gap = Space.Sm,
                Justify = "between",
            },
            new TextBox(
                "textbox:review-transcript-search",
                "Search archived transcript",
                Value: s.TranscriptSearchQuery ?? string.Empty,
                Placeholder: "Filter transcript by keyword or speaker...",
                LiveChange: true).Sends(new CallsSetTranscriptSearch()),
        };

        if (review.Transcript.Length == 0)
        {
            transcriptNodes.Add(new Text("No transcript lines were captured during this call.") { Tone = "muted" });
        }
        else if (filteredTranscript.Length == 0)
        {
            transcriptNodes.Add(new Text($"No transcript lines match \"{searchQuery}\".") { Tone = "muted" });
        }
        else
        {
            for (var i = 0; i < filteredTranscript.Length; i++)
            {
                var line = filteredTranscript[i];
                var timeLabel = line.At.ToString("HH:mm", CultureInfo.InvariantCulture);
                transcriptNodes.Add(new Panel(
                    $"review-tx:{i}:{timeLabel}:{line.Speaker}:{line.Text.GetHashCode()}",
                    [
                        Layout.VStack(
                            Space.Xs,
                            Layout.HStack(
                                Space.Xs,
                                new Badge(line.Speaker, string.Equals(line.Speaker, "Assistant", StringComparison.OrdinalIgnoreCase) || string.Equals(line.Speaker, "Ino", StringComparison.OrdinalIgnoreCase) ? "success" : "info"),
                                new Text(timeLabel) { Tone = "muted", Tabular = true }),
                            new Text(line.Text) { Selectable = true }),
                    ],
                    Surface: "subtle",
                    Padding: 10));
            }
        }

        var reviewBlocks = new List<Node>();
        if (!string.IsNullOrWhiteSpace(s.StatusBanner))
        {
            reviewBlocks.Add(new Banner("banner:calls-review-status", s.StatusBanner, Tone: UiTone.Success));
        }

        reviewBlocks.Add(new Panel(
            "panel:call-review",
            [
                Layout.VStack(
                    Space.Md,
                    new Row(
                        [
                            new Button("btn:close-review", "Back to Lobby", Command: Sends(new CallsCloseReview()), Icon: "arrow-left", Variant: ButtonVariant.Ghost).WithSize(ControlSize.Sm),
                            Layout.HStack(
                                Space.Xs,
                                [
                                    new Badge(duration, "info"),
                                    .. participants.Select(static p => (Node)new Badge(p, "neutral")),
                                ]),
                        ])
                    {
                        Gap = Space.Sm,
                        Justify = "between",
                    },
                    new Heading(
                        string.IsNullOrWhiteSpace(review.Summary) ? $"Call · {review.CallId}" : review.Summary!,
                        Level: 2,
                        Subtitle: $"{review.StartedAt.ToString("MMM dd, yyyy · HH:mm", CultureInfo.InvariantCulture)} · {review.Transcript.Length} {(review.Transcript.Length == 1 ? "line" : "lines")}"),
                    Layout.HStack(
                        Space.Sm,
                        new Button("btn:copy-summary", "Copy Markdown", Intent: new Intent(IntentKind.Copy, reviewMarkdown), Icon: "copy", Variant: ButtonVariant.Primary),
                        new Button("btn:export-review-transcript", "Export Transcript", Command: Sends(new CallsExportTranscript(review.CallId)), Icon: "download", Variant: ButtonVariant.Secondary),
                        new Button("btn:send-followup", "Send Follow-up to Chat", Command: Sends(new CallsSendFollowUp(review.CallId)), Icon: "send", Variant: ButtonVariant.Secondary))),
            ]));

        reviewBlocks.Add(new Panel("panel:call-review-summary", [Layout.VStack(Space.Sm, [.. summaryChildren])]));
        reviewBlocks.Add(new Panel("panel:call-review-transcript", [Layout.VStack(Space.Sm, [.. transcriptNodes])]));

        return new ScrollViewer(
            "scroll:calls-review",
            Layout.VStack(Space.Md, [.. reviewBlocks]),
            MaxContentWidth: 740,
            Padding: Space.Lg);
    }

    private async Task LoadRecentCallsAsync()
    {
        if (!IsAttached) { return; }
        try
        {
            var archive = ResolveContract<ICallArchive>(ICallArchive.IdOf(Id.Brain));
            _recentCalls = await archive.ListAsync(20);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or TimeoutException)
        {
            // Keep existing list if archive is unavailable in isolated unit tests.
        }
    }

    private async Task<CallRecordDto> BuildOrLoadPostCallRecordAsync(
        string roomId,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        bool wasVideo,
        string[] remoteParticipants,
        CallScreenTranscriptEntry[] capturedLines)
    {
        if (IsAttached)
        {
            try
            {
                var archive = ResolveContract<ICallArchive>(ICallArchive.IdOf(Id.Brain));
                if (await archive.ReadAsync(roomId) is { } existingRecord)
                {
                    return existingRecord;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or TimeoutException)
            {
                // Fall back to building the post-call record from captured session state.
            }
        }

        var mode = wasVideo ? "video" : "voice";
        var elapsed = endedAt > startedAt ? endedAt - startedAt : TimeSpan.FromSeconds(1);
        var durationLabel = CallSummaryFormatter.FormatDuration(elapsed);
        var hostBrain = IsAttached ? Id.Brain.Value : "owner";
        var participants = new List<CallRecordParticipantDto>
        {
            new(hostBrain, hostBrain, "You", CallRecordParticipantDto.RoleHost),
            new("assistant", null, "Assistant", CallRecordParticipantDto.RoleParticipant),
        };
        foreach (var peer in remoteParticipants)
        {
            if (!string.IsNullOrWhiteSpace(peer))
            {
                participants.Add(new(peer.Trim(), peer.Trim(), peer.Trim(), CallRecordParticipantDto.RoleParticipant));
            }
        }

        var transcriptLines = capturedLines
            .Select((l, idx) => new CallTranscriptLine($"turn-{idx + 1}", l.Speaker, l.Speaker, l.Text, endedAt, true))
            .ToArray();
        var transcriptDtos = transcriptLines
            .Select(static l => new CallTranscriptLineDto(l.Speaker, l.Text, l.At, l.SpeakerId))
            .ToArray();
        var participantNames = participants.Select(static p => p.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var structured = CallSummaryGenerator.GenerateFallback(transcriptDtos, participantNames, [], elapsed, mode);

        var label = wasVideo ? "Video call" : "Voice call";
        var record = new CallRecordDto(
            CallId: roomId,
            HostBrain: hostBrain,
            ConversationId: string.Equals(roomId, "assistant", StringComparison.OrdinalIgnoreCase) ? ChatDefaults.MainThreadId : roomId,
            StartedAt: startedAt,
            EndedAt: endedAt,
            Media: mode,
            Participants: [.. participants],
            Transcript: transcriptLines,
            Summary: $"{label} · {durationLabel}",
            SummaryProse: structured.SummaryProse,
            KeyDecisions: structured.KeyDecisions,
            ActionItems: structured.ActionItems,
            ToolsUsed: []);

        if (IsAttached && transcriptLines.Length > 0)
        {
            try
            {
                var archive = ResolveContract<ICallArchive>(ICallArchive.IdOf(Id.Brain));
                await archive.SaveHostedAsync(record, []);
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or TimeoutException)
            {
                // Best-effort archive save when leaving from CallsScreen.
            }
        }

        return record;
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
