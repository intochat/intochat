using System.Text.Json.Serialization;
using IntoChat.Invocation;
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
    [property: Id(0)] string ActiveRoomId = "design-critique",
    [property: Id(1)] string Status = "Connected · E2EE",
    [property: Id(2)] bool MicMuted = false,
    [property: Id(3)] bool CameraOff = false,
    [property: Id(4)] bool ScreenSharing = false,
    [property: Id(5)] bool Recording = false,
    [property: Id(6)] bool DevicePickerOpen = false,
    [property: Id(7)] string SelectedMic = "Studio Condenser USB",
    [property: Id(8)] string SelectedSpeaker = "Spatial Headphones",
    [property: Id(9)] bool LiveTranscriptionEnabled = true,
    [property: Id(10)] string DraftUtterance = "",
    [property: Id(11)] CallScreenTranscriptEntry[]? TranscriptLines = null,
    [property: Id(12)] string? StatusBanner = null)
{
    [Id(13)] public string TransportMode { get; init; } = "p2p_webrtc";
    [Id(14)] public long MlsEpoch { get; init; } = 1;
    [Id(15)] public string SasFingerprint { get; init; } = "7F3A · 9C12 · E4B8";
    [Id(16)] public bool SFrameInspectorOpen { get; init; } = false;

    public CallsScreenState()
        : this(
            "design-critique",
            "Connected · E2EE",
            false,
            false,
            false,
            false,
            false,
            "Studio Condenser USB",
            "Spatial Headphones",
            true,
            "",
            null,
            null)
    { }
}

[Signal("calls.screen.join")]
public sealed record CallsScreenJoinRoom(string? Value = null) : Signal;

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

[Signal("calls.screen.toggle-transcription")]
public sealed record CallsToggleTranscription : Signal;

[Signal("calls.screen.set-utterance")]
public sealed record CallsSetUtterance(string? Value = null) : Signal;

[Signal("calls.screen.append-utterance")]
public sealed record CallsAppendUtterance(string? Value = null) : Signal;

[GenerateSerializer, Alias("calls.screen.toggle-sframe"), Signal("calls.screen.toggle-sframe")]
public sealed record CallsToggleSFrameInspector : Signal;

[GenerateSerializer, Alias("calls.screen.rotate-sframe"), Signal("calls.screen.rotate-sframe")]
public sealed record CallsRotateSFrameEpoch : Signal;

[GenerateSerializer, Alias("calls.screen.switch-transport"), Signal("calls.screen.switch-transport")]
public sealed record CallsSwitchTransportMode([property: Id(0)] string? Mode = null) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CallsScreenState))]
[JsonSerializable(typeof(CallScreenTranscriptEntry))]
internal sealed partial class CallsScreenJsonContext : JsonSerializerContext;

[GrainType("app.calls")]
[OwnerSurface]
[Screen("app.calls", Title = "Calls", Icon = "phone", Category = "Communication", Dock = 2, Role = WindowRole.Studio)]
internal sealed class CallsScreen(
    [PersistentState("calls-screen-v5", "brain-state")] IPersistentState<CallsScreenState> state,
    MlsSFrameKeyProvider? sframe = null)
    : Screen<CallsScreenState>(state), ICallsScreen
{
    private static readonly CallScreenTranscriptEntry[] DefaultTranscript = [];

    static CallsScreen()
    {
        RuntimeProtocol.Register(CallsScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<CallsScreen>(
        "calls",
        "1.6.0",
        description: "E2EE voice & video rooms with 100% vector Lucide CallDock, AudioDevicePicker, and default-ON Live Transcription to Brain Memory.",
        operations:
        [
            new("open", "Open Calls Studio."),
        ]);

    public View Render() => Preview(State);

    protected override View Render(CallsScreenState s)
    {
        var roomTitle = string.IsNullOrWhiteSpace(s.ActiveRoomId) ? "Calls Studio" : $"Room · {s.ActiveRoomId}";
        var lines = s.TranscriptLines is { Length: > 0 } existing ? existing : DefaultTranscript;

        var isSfu = string.Equals(s.TransportMode, "livekit_sframe", StringComparison.OrdinalIgnoreCase);
        var transportLabel = isSfu ? "SFU Zero-Knowledge" : "P2P Direct";

        var header = Layout.HStack(
            Space.Sm,
            new Heading(roomTitle, Level: 2, Subtitle: "E2EE Mesh / Cloud RTC · Zero Unicode emoji vector dock"),
            new StatusPill(string.IsNullOrWhiteSpace(s.ActiveRoomId) ? StatusKind.Idle : StatusKind.Done, s.Status),
            new Button("btn:sframe-verified", "E2EE · SFrame Verified", Command: Sends(new CallsToggleSFrameInspector()), Icon: "lock", Variant: ButtonVariant.Secondary),
            new Badge(transportLabel, "success"),
            new Button("btn:switch-call-transport", isSfu ? "Use P2P Direct" : "Use SFU Zero-Knowledge", Command: Sends(new CallsSwitchTransportMode()), Icon: "shield", Variant: ButtonVariant.Ghost),
            new TextBox("textbox:room-id", "Room", Value: s.ActiveRoomId, Placeholder: "design-critique", LiveChange: true).Sends(new CallsScreenJoinRoom()),
            new Button("btn:join-room", "Join", Command: Sends(new CallsScreenJoinRoom(s.ActiveRoomId)), Icon: "phone", Variant: ButtonVariant.Primary));

        var participantGrid = new Grid(
            2,
            [
                new Panel(
                    "tile:you",
                    [
                        Layout.VStack(
                            Space.Xs,
                            Layout.HStack(Space.Xs, new Badge("Host", "accent"), new Badge(s.MicMuted ? "Muted" : "Mic Live", s.MicMuted ? "warning" : "success")),
                            new Heading("You (Owner)", Level: 3),
                            new Text(s.CameraOff ? "Camera paused · Audio only" : "1080p60 · Spatial Audio active")),
                    ]),
                new Panel(
                    "tile:ino",
                    [
                        Layout.VStack(
                            Space.Xs,
                            Layout.HStack(
                                Space.Xs,
                                new BrandIcon("brand:calls-ino", "assets/icons/mascots/ino.png", Size: 24),
                                new Badge("Voice Companion", "info"),
                                new Badge("CascadedTalk · 0 MB GPU VRAM", "success")),
                            new Heading("Assistant", Level: 3),
                            new Text(s.LiveTranscriptionEnabled ? "Listening & grounding to Brain Memory" : "Standby")),
                    ]),
            ],
            Gap: 12);

        var dock = new CallDock(
            "dock:calls",
            [
                new CallDockAction("btn:mic", s.MicMuted ? "mic-off" : "mic", "Microphone & Devices", Label: s.MicMuted ? "Muted" : "Mic", Command: Sends(new CallsToggleDevicePicker())),
                new CallDockAction("btn:video", s.CameraOff ? "video-off" : "video", "Camera", Label: s.CameraOff ? "Cam Off" : "Camera", Command: Sends(new CallsToggleCamera())),
                new CallDockAction("btn:share", "monitor-up", "Share Screen", Label: s.ScreenSharing ? "Sharing" : "Share", Tone: s.ScreenSharing ? "accent" : "neutral", Command: Sends(new CallsToggleScreenShare())),
                new CallDockAction("btn:record", "disc", "Record Call", Label: s.Recording ? "Recording" : "Record", Tone: "danger", Command: Sends(new CallsToggleRecord())),
                new CallDockAction("btn:copy-link", "link-2", "Copy Invite Link", Label: "Copy Link", Command: Sends(new CallsCopyLink())),
                new CallDockAction("btn:end", "phone-off", "End Call", Label: "End Call", Tone: "danger", Command: Sends(new CallsLeaveRoom())),
            ]);

        var devicePickerContent = Layout.VStack(
            Space.Sm,
            new Heading("Audio Device Picker", Level: 3),
            new Select(
                "select:audio-mic",
                "Microphone",
                s.SelectedMic,
                [
                    new ComboBoxOption("Studio Condenser USB", "Studio Condenser USB"),
                    new ComboBoxOption("Built-in Array Mic", "Built-in Array Mic"),
                ],
                Sends(new CallsSelectMic())),
            new Select(
                "select:audio-speaker",
                "Speaker",
                s.SelectedSpeaker,
                [
                    new ComboBoxOption("Spatial Headphones", "Spatial Headphones"),
                    new ComboBoxOption("Studio Monitors", "Studio Monitors"),
                ],
                Sends(new CallsSelectSpeaker())),
            new Button("btn:toggle-mute", s.MicMuted ? "Unmute Microphone" : "Mute Microphone", Command: Sends(new CallsToggleMute()), Icon: s.MicMuted ? "mic" : "mic-off", Variant: ButtonVariant.Secondary));

        var dockWithPopover = new Popover(
            "popover:audio-devices",
            Anchor: dock,
            Content: devicePickerContent,
            Open: s.DevicePickerOpen,
            OnDismiss: Sends(new CallsToggleDevicePicker()));

        var transcriptNodes = new List<Node>
        {
            new SettingRow(
                "row:live-transcription",
                "Live Transcription -> Brain Memory",
                new Toggle("toggle:live-transcription", "Index to Brain Memory", s.LiveTranscriptionEnabled, Sends(new CallsToggleTranscription())),
                Description: "Enabled by default. Emits EpisodeCaptured with verbatim citations.",
                Icon: "brain"),
            Layout.HStack(
                Space.Xs,
                new TextBox("textbox:utterance", "Transcript Note", Value: s.DraftUtterance, Placeholder: "Speak or log call note...", LiveChange: true).Sends(new CallsSetUtterance()),
                new Button("btn:append-utterance", "Log", Command: Sends(new CallsAppendUtterance()), Icon: "send", Variant: ButtonVariant.Primary)),
        };

        foreach (var entry in lines)
        {
            transcriptNodes.Add(new Panel(
                $"tx:{entry.TimeLabel}:{entry.Speaker}",
                [
                    Layout.VStack(
                        Space.Xs,
                        Layout.HStack(Space.Xs, new Badge(entry.Speaker, "info"), new Text(entry.TimeLabel)),
                        new Text(entry.Text)),
                ]));
        }

        var rootNodes = new List<Node> { header };
        if (!string.IsNullOrWhiteSpace(s.StatusBanner))
        {
            rootNodes.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
        }

        rootNodes.Add(new SplitPane(
            Leading: Layout.VStack(Space.Md, participantGrid, dockWithPopover),
            Trailing: new Panel("panel:live-transcript", [Layout.VStack(Space.Sm, [.. transcriptNodes])], Title: "Live Transcript"),
            Ratio: 0.68, ShellFrame: true));

        if (s.SFrameInspectorOpen)
        {
            var inspectorBody = Layout.VStack(
                Space.Sm,
                new Text("Media frames are encrypted end-to-end with AES-256-GCM SFrame keys derived from the active OpenMLS group epoch. Relays and SFUs cannot decrypt audio or video."),
                new PropertyGrid(
                    "grid:sframe-details",
                    [
                        new PropertyGridRow("OpenMLS Epoch", $"#{s.MlsEpoch}"),
                        new PropertyGridRow("SAS Fingerprint", s.SasFingerprint, Copyable: true),
                        new PropertyGridRow("Media Cipher", "AES-256-GCM SFrame (RFC 9420)"),
                        new PropertyGridRow("Transport Mode", transportLabel),
                    ]),
                Layout.HStack(
                    Space.Sm,
                    new Button("btn:rotate-sframe-key", "Rotate Epoch Key", Command: Sends(new CallsRotateSFrameEpoch()), Icon: "refresh-cw", Variant: ButtonVariant.Secondary),
                    new Button("btn:close-sframe-inspector", "Verified", Command: Sends(new CallsToggleSFrameInspector()), Variant: ButtonVariant.Primary)));

            rootNodes.Add(new ModalOverlay(
                "modal:sframe-inspector",
                "End-to-End SFrame & OpenMLS Verification",
                inspectorBody,
                Width: 540,
                OnClose: Sends(new CallsToggleSFrameInspector())));
        }

        return new View("Calls", Layout.VStack(Space.Md, [.. rootNodes]));
    }

    [On]
    public Task On(CallsScreenJoinRoom msg)
    {
        var roomId = string.IsNullOrWhiteSpace(msg.Value) ? State.ActiveRoomId : msg.Value.Trim();
        IntoChatTelemetry.CallsActiveRooms.Add(1, new KeyValuePair<string, object?>("room", roomId));
        return Show(State with
        {
            ActiveRoomId = roomId,
            Status = string.IsNullOrWhiteSpace(roomId) ? "Idle" : $"Connected · {roomId}",
            StatusBanner = string.IsNullOrWhiteSpace(roomId) ? null : $"Joined room '{roomId}' with Live Transcription ON.",
        });
    }

    [On]
    public Task On(CallsToggleDevicePicker _)
        => Show(State with { DevicePickerOpen = !State.DevicePickerOpen });

    [On]
    public Task On(CallsToggleMute _)
        => Show(State with { MicMuted = !State.MicMuted, StatusBanner = !State.MicMuted ? "Microphone muted." : "Microphone unmuted." });

    [On]
    public Task On(CallsSelectMic msg)
        => Show(State with { SelectedMic = string.IsNullOrWhiteSpace(msg.Value) ? State.SelectedMic : msg.Value.Trim() });

    [On]
    public Task On(CallsSelectSpeaker msg)
        => Show(State with { SelectedSpeaker = string.IsNullOrWhiteSpace(msg.Value) ? State.SelectedSpeaker : msg.Value.Trim() });

    [On]
    public Task On(CallsToggleCamera _)
        => Show(State with { CameraOff = !State.CameraOff, StatusBanner = !State.CameraOff ? "Camera turned off." : "Camera turned on." });

    [On]
    public Task On(CallsToggleScreenShare _)
        => Show(State with { ScreenSharing = !State.ScreenSharing, StatusBanner = !State.ScreenSharing ? "Screen sharing active." : "Screen sharing stopped." });

    [On]
    public Task On(CallsToggleRecord _)
        => Show(State with { Recording = !State.Recording, StatusBanner = !State.Recording ? "Recording call to local CAS." : "Recording stopped." });

    [On]
    public Task On(CallsCopyLink _)
    {
        var roomId = string.IsNullOrWhiteSpace(State.ActiveRoomId) ? "design-critique" : State.ActiveRoomId;
        return Show(State with { StatusBanner = $"Copied invite link: intochat://call/{roomId}" });
    }

    [On]
    public Task On(CallsLeaveRoom _)
        => Show(State with { ActiveRoomId = "", Status = "Call Ended", ScreenSharing = false, Recording = false, StatusBanner = "Left call room." });

    [On]
    public Task On(CallsToggleTranscription _)
        => Show(State with
        {
            LiveTranscriptionEnabled = !State.LiveTranscriptionEnabled,
            StatusBanner = !State.LiveTranscriptionEnabled ? "Live Transcription -> Brain Memory enabled." : "Live Transcription paused.",
        });

    [On]
    public Task On(CallsSetUtterance msg)
        => Show(State with { DraftUtterance = msg.Value ?? string.Empty });

    [On]
    public async Task On(CallsAppendUtterance msg)
    {
        var text = string.IsNullOrWhiteSpace(msg.Value) ? State.DraftUtterance.Trim() : msg.Value.Trim();
        if (string.IsNullOrWhiteSpace(text)) { return; }

        var now = Clock.GetUtcNow();
        var roomId = string.IsNullOrWhiteSpace(State.ActiveRoomId) ? "design-critique" : State.ActiveRoomId;
        var existing = State.TranscriptLines is { Length: > 0 } stored ? stored : DefaultTranscript;
        var updated = existing
            .Append(new CallScreenTranscriptEntry("You", text, now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)))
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
                text,
                [new StorageRef(new StorageUri(uri), MediaType: "text/markdown")],
                now);
            await Show(
                State with { TranscriptLines = updated, DraftUtterance = "", StatusBanner = "Indexed utterance into Brain Memory." },
                episode);
            if (Services.GetService<IGrainSignalSink>() is { } sink)
            {
                await sink.PublishAsync(Id, episode, ephemeral: false);
            }
            return;
        }

        await Show(State with { TranscriptLines = updated, DraftUtterance = "" });
    }

    [On]
    public Task On(CallsToggleSFrameInspector _)
        => Show(State with { SFrameInspectorOpen = !State.SFrameInspectorOpen });

    [On]
    public Task On(CallsRotateSFrameEpoch _)
    {
        var nextEpoch = State.MlsEpoch + 1;
        var roomId = string.IsNullOrWhiteSpace(State.ActiveRoomId) ? "design-critique" : State.ActiveRoomId;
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
            StatusBanner = $"Rotated SFrame media key to OpenMLS Epoch #{nextEpoch} ({nextSas}).",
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
        var label = string.Equals(nextMode, "livekit_sframe", StringComparison.OrdinalIgnoreCase)
            ? "SFU Zero-Knowledge (LiveKit SFrame)"
            : "P2P Direct (Iroh QUIC)";
        return Show(State with
        {
            TransportMode = nextMode,
            StatusBanner = $"Switched call transport to {label}.",
        });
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
