import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_overlay_shell.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_session_controller.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_stage_view.dart';
import 'package:intochat_os_flutter_shell/src/calls/media_device_controller.dart';
import 'package:intochat_os_flutter_shell/src/calls/talk_call_session_controller.dart';
import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/src/widgets/voice/audio_out.dart';
import 'package:intochat_os_flutter_shell/src/widgets/voice/mic_stream.dart';
import 'package:intochat_os_flutter_shell/src/widgets/voice/talk_socket.dart';
import 'package:livekit_client/livekit_client.dart';
import 'package:stream_channel/stream_channel.dart';
import 'package:web_socket_channel/web_socket_channel.dart';

class _FakeCallSession extends ChangeNotifier implements CallSessionController {
  _FakeCallSession({
    this.callTitle = 'Ino',
    bool initialVideoEnabled = false,
    this.inoPhase = CallAgentPhase.listening,
  }) : _cameraEnabled = initialVideoEnabled;

  @override
  final String callTitle;
  @override
  String get conversationId => 'main';
  @override
  String? get roomId => 'call-main';

  bool _disposed = false;
  bool _connected = true;
  bool _micEnabled = true;
  bool _speakerMuted = false;
  bool _cameraEnabled;
  bool _canPlaybackAudio = true;
  @override
  CallAgentPhase inoPhase;
  bool _pushToAskActive = false;

  static const CallDeviceCapabilities _capabilities = CallDeviceCapabilities(
    canSelectMic: true,
    canSelectSpeaker: true,
    canSelectCamera: true,
    canToggleVideo: true,
    canInvite: true,
    canPushToAsk: true,
    canInterrupt: true,
    canAnswer: true,
  );

  int toggleCameraCalls = 0;
  int toggleMicCalls = 0;
  int toggleSpeakerCalls = 0;
  int pushToAskCalls = 0;
  int interruptCalls = 0;
  int disconnectCalls = 0;

  final List<CallCaptionEntry> _captions = <CallCaptionEntry>[];
  final List<CallToolActivity> _tools = <CallToolActivity>[];
  List<RemoteParticipant> _remoteParticipants = const [];

  void setRemoteParticipants(List<RemoteParticipant> participants) {
    _remoteParticipants = participants;
    notifyListeners();
  }

  void addCaption(CallCaptionEntry entry) {
    _captions.add(entry);
    notifyListeners();
  }

  void addTool(CallToolActivity tool) {
    _tools.add(tool);
    notifyListeners();
  }

  @override
  bool get isDisposed => _disposed;
  @override
  bool get isConnected => _connected;
  @override
  bool get isConnecting => false;
  @override
  bool get isReconnecting => false;
  @override
  DateTime? get connectedAt =>
      DateTime.now().subtract(const Duration(seconds: 42));
  @override
  Duration get elapsed => const Duration(seconds: 42);
  @override
  bool get isMicEnabled => _micEnabled;
  @override
  bool get isSpeakerMuted => _speakerMuted;
  @override
  bool get isCameraEnabled => _cameraEnabled;
  @override
  bool get canPlaybackAudio => _canPlaybackAudio;
  @override
  double get localAudioLevel => 0.35;
  @override
  double get remoteAudioLevel =>
      inoPhase == CallAgentPhase.speaking ? 0.6 : 0.0;
  @override
  bool get includeIno => true;
  @override
  bool get agentDispatched => true;
  @override
  String? get agentDispatchError => null;
  @override
  bool get isInoConnected => true;
  @override
  String? get inoState => inoPhase.name;
  @override
  bool get pushToAskActive => _pushToAskActive;
  @override
  bool get canSummonIno => false;
  @override
  String? get error => null;
  @override
  String? get inoError => null;
  @override
  List<CallCaptionEntry> get captions => List.unmodifiable(_captions);
  @override
  List<CallToolActivity> get activeTools => List.unmodifiable(_tools);
  @override
  CallDeviceCapabilities get capabilities => _capabilities;
  @override
  int get localTrackPublishRevision => 0;
  @override
  Room? get liveKitRoom => null;
  @override
  LocalParticipant? get localParticipant => null;
  @override
  List<RemoteParticipant> get remoteParticipants => _remoteParticipants;
  @override
  List<Participant> get allParticipants => const [];
  @override
  bool get hasAnyActiveVideo => _cameraEnabled;
  @override
  CallSurfaceMode get preferredSurfaceMode => hasAnyActiveVideo
      ? CallSurfaceMode.videoStage
      : CallSurfaceMode.audioStage;

  @override
  Future<void> toggleMic() async {
    toggleMicCalls++;
    _micEnabled = !_micEnabled;
    notifyListeners();
  }

  @override
  Future<void> toggleSpeakerMute() async {
    toggleSpeakerCalls++;
    _speakerMuted = !_speakerMuted;
    notifyListeners();
  }

  @override
  Future<void> toggleCamera() async {
    toggleCameraCalls++;
    _cameraEnabled = !_cameraEnabled;
    notifyListeners();
  }

  @override
  Future<void> enableAudioPlayback() async {
    _canPlaybackAudio = true;
    notifyListeners();
  }

  @override
  Future<void> sendPushToAsk({bool active = true}) async {
    pushToAskCalls++;
    _pushToAskActive = active;
    notifyListeners();
  }

  @override
  Future<void> sendInterrupt() async {
    interruptCalls++;
    inoPhase = CallAgentPhase.listening;
    notifyListeners();
  }

  @override
  Future<void> summonIno() async {}

  @override
  void clearError() {}

  @override
  Future<void> disconnect() async {
    disconnectCalls++;
    _connected = false;
    notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    super.dispose();
  }
}

class _FakeMicStream implements MicStream {
  final StreamController<Uint8List> controller = StreamController<Uint8List>();
  bool started = false;
  bool stopped = false;

  @override
  Future<Stream<Uint8List>> start() async {
    started = true;
    return controller.stream;
  }

  @override
  Future<void> stop() async {
    stopped = true;
    if (!controller.isClosed) await controller.close();
  }
}

class _FakeAudioOut implements AudioOut {
  bool started = false;
  bool stopped = false;
  int flushCount = 0;
  final List<Uint8List> pushed = <Uint8List>[];

  @override
  Future<void> start(int sampleRate) async {
    started = true;
  }

  @override
  void push(Uint8List pcm16) {
    pushed.add(pcm16);
  }

  @override
  void flush() {
    flushCount++;
  }

  @override
  Future<void> playClip(Uint8List wav) async {}

  @override
  Future<void> stop() async {
    stopped = true;
  }
}

class _FakeWebSocketChannel extends StreamChannelMixin<dynamic>
    implements WebSocketChannel {
  _FakeWebSocketChannel() {
    _sink = _FakeWebSocketSink(outbound);
  }

  final StreamController<dynamic> inbound =
      StreamController<dynamic>.broadcast();
  final List<dynamic> outbound = <dynamic>[];
  late final _FakeWebSocketSink _sink;

  @override
  Stream<dynamic> get stream => inbound.stream;

  @override
  WebSocketSink get sink => _sink;

  @override
  int? get closeCode => null;

  @override
  String? get closeReason => null;

  @override
  String? get protocol => null;

  @override
  Future<void> get ready => Future<void>.value();
}

class _FakeWebSocketSink implements WebSocketSink {
  _FakeWebSocketSink(this.outbound);

  final List<dynamic> outbound;
  bool closed = false;

  @override
  void add(dynamic data) => outbound.add(data);

  @override
  void addError(Object error, [StackTrace? stackTrace]) {}

  @override
  Future<dynamic> addStream(Stream<dynamic> stream) => stream.forEach(add);

  @override
  Future<dynamic> close([int? closeCode, String? closeReason]) async {
    closed = true;
  }

  @override
  Future<dynamic> get done => Future<void>.value();
}

void main() {
  test(
    'call_stage_view.dart obeys DESIGN.md §13.5 Warm Ink & Lucide hygiene',
    () {
      final source = File('lib/src/calls/call_stage_view.dart')
          .readAsStringSync();
      expect(source.contains('Color(0x'), isFalse);
      expect(RegExp(r'\bColors\.').hasMatch(source), isFalse);
      expect(RegExp(r'\bIcons\.').hasMatch(source), isFalse);
      expect(source.contains('FontStyle.italic'), isFalse);
    },
  );

  testWidgets(
    'CallStageView switches live between audioStage and videoStage on toggleCamera with split device pickers',
    (tester) async {
      tester.view.physicalSize = const Size(1000, 700);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final session = _FakeCallSession(initialVideoEnabled: false);
      addTearDown(session.dispose);
      final devices = MediaDeviceController(listenDeviceChanges: false);
      addTearDown(devices.dispose);

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: CallStageView(
            session: session,
            devices: devices,
            onMinimize: () {},
            onClose: () {},
          ),
        ),
      );
      await tester.pump();

      // Starts in audio-only orb stage with split-button Mic, Speaker, and Camera controls.
      expect(find.byKey(const ValueKey('call-audio-stage')), findsOneWidget);
      expect(find.byKey(const ValueKey('call-video-stage')), findsNothing);
      expect(find.byTooltip('Switch Microphone'), findsOneWidget);
      expect(find.byTooltip('Switch Speaker'), findsOneWidget);
      expect(find.byTooltip('Switch Camera'), findsOneWidget);

      // Cam Off uses calm neutral styling rather than error-red styling.
      final camOffText = tester.widget<Text>(find.text('Cam Off'));
      final stageColors = UiTheme.intochat(Brightness.dark)
          .extension<UiColors>()!;
      expect(camOffText.style?.color, isNot(equals(stageColors.error)));
      expect(camOffText.style?.color, equals(stageColors.textMuted));

      // Open mic device picker while in audio-only voice call, then close it.
      await tester.tap(find.byTooltip('Switch Microphone'));
      await tester.pump();
      expect(find.text('MICROPHONE'), findsOneWidget);
      await tester.tapAt(const Offset(10, 10));
      await tester.pump();
      expect(find.text('MICROPHONE'), findsNothing);

      // Turn camera on mid-call -> switches to videoStage without reconnect.
      await tester.tap(find.text('Cam Off'));
      await tester.pump();
      expect(session.toggleCameraCalls, 1);
      expect(find.byKey(const ValueKey('call-video-stage')), findsOneWidget);
      expect(find.byKey(const ValueKey('call-audio-stage')), findsNothing);

      // Turn camera back off -> returns to audioStage seamlessly.
      await tester.tap(find.text('Camera'));
      await tester.pump();
      expect(session.toggleCameraCalls, 2);
      expect(find.byKey(const ValueKey('call-audio-stage')), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'CallStageView supports transcript rail toggle, Ask Ino, Interrupt when speaking, and zero overflow at compact sizes',
    (tester) async {
      for (final size in [
        const Size(360, 300),
        const Size(640, 420),
        const Size(1000, 700),
      ]) {
        tester.view.physicalSize = size;
        tester.view.devicePixelRatio = 1.0;

        final session = _FakeCallSession(
          callTitle: 'Ino Studio Huddle With Very Long Title',
          initialVideoEnabled: false,
          inoPhase: CallAgentPhase.speaking,
        );
        session.addCaption(
          const CallCaptionEntry(
            turnId: 't1',
            speaker: 'You',
            text: 'Can you check my calendar?',
            isFinal: true,
          ),
        );
        session.addCaption(
          const CallCaptionEntry(
            turnId: 't2',
            speaker: 'Ino',
            text: 'Sure, checking your calendar for today.',
            isFinal: true,
          ),
        );
        session.addTool(
          const CallToolActivity(
            callId: 'c1',
            name: 'calendar_read',
            status: 'done',
            label: 'Checked calendar',
          ),
        );
        final devices = MediaDeviceController(listenDeviceChanges: false);

        await tester.pumpWidget(
          MaterialApp(
            theme: UiTheme.intochat(Brightness.dark),
            home: CallStageView(
              session: session,
              devices: devices,
              onMinimize: () {},
              onClose: () {},
            ),
          ),
        );
        await tester.pump();

        // 1:1 call while speaking: Interrupt button and tap-to-interrupt orb are exposed, while Ask Ino is hidden.
        expect(find.byKey(const ValueKey('ask-ino-button')), findsNothing);
        final interruptBtn = find.byKey(const ValueKey('interrupt-ino-button'));
        expect(interruptBtn, findsOneWidget);
        await tester.ensureVisible(interruptBtn);
        await tester.tap(interruptBtn);
        await tester.pump();
        expect(session.interruptCalls, 1);
        expect(session.inoPhase, CallAgentPhase.listening);
        expect(
          find.byKey(const ValueKey('interrupt-ino-button')),
          findsNothing,
        );
        // Audio stage already displays Speaking/Listening under the orb, avoiding a duplicate top badge.
        expect(find.byKey(const ValueKey('ino-state-badge')), findsNothing);
        expect(
          find.byKey(const ValueKey('call-transcript-rail')),
          findsNothing,
        );

        // Toggle transcript rail open and verify zero overflow.
        final transcriptToggle = find.byKey(
          const ValueKey('call-transcript-toggle'),
        );
        await tester.ensureVisible(transcriptToggle);
        await tester.pump();
        await tester.tap(transcriptToggle);
        await tester.pump();
        expect(
          find.byKey(const ValueKey('call-transcript-rail')),
          findsOneWidget,
        );
        expect(find.text('Can you check my calendar?'), findsOneWidget);
        expect(tester.takeException(), isNull);

        // Group call with a remote human: Ask Ino appears when Ino is listening.
        session.inoPhase = CallAgentPhase.listening;
        session.setRemoteParticipants([_FakeRemoteHuman()]);
        await tester.pump();
        final askBtn = find.byKey(const ValueKey('ask-ino-button'));
        expect(askBtn, findsOneWidget);
        await tester.ensureVisible(askBtn);
        await tester.tap(askBtn);
        await tester.pump();
        expect(session.pushToAskCalls, 1);
        expect(tester.takeException(), isNull);

        session.dispose();
        devices.dispose();
        await tester.pumpWidget(const SizedBox.shrink());
        tester.view.resetPhysicalSize();
        tester.view.resetDevicePixelRatio();
      }
    },
  );

  testWidgets(
    'showCallOverlay preserves CallStageView state across PiP minimize/expand and calls onClosed',
    (tester) async {
      tester.view.physicalSize = const Size(900, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final session = _FakeCallSession(initialVideoEnabled: false);

      late BuildContext hostContext;
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: Builder(
            builder: (ctx) {
              hostContext = ctx;
              return const Scaffold(body: SizedBox.expand());
            },
          ),
        ),
      );

      var closed = false;
      showCallOverlay(
        context: hostContext,
        session: session,
        onClosed: () => closed = true,
      );
      await tester.pumpAndSettle();

      final stateBefore = tester.state(find.byType(CallStageView));
      await tester.tap(find.text('Minimize'));
      await tester.pumpAndSettle();

      expect(find.byType(MinimizedCallPill), findsOneWidget);
      expect(find.text('00:42'), findsOneWidget);

      await tester.tap(find.byTooltip('Expand call'));
      await tester.pumpAndSettle();
      expect(
        identical(stateBefore, tester.state(find.byType(CallStageView))),
        isTrue,
      );

      await tester.tap(find.text('Leave'));
      await tester.pumpAndSettle();
      expect(closed, isTrue);
      expect(session.disconnectCalls, 1);
    },
  );

  test('TalkCallSessionController adapts /ai/talk WebSocket events, mute, speaker mute, interrupt, and teardown', () async {
    final channel = _FakeWebSocketChannel();
    final mic = _FakeMicStream();
    final out = _FakeAudioOut();
    final controller = TalkCallSessionController(
      conversationId: 'main',
      callTitle: 'Ino',
      connectSocket: () async => TalkSocket(channel),
      mic: mic,
      out: out,
    );

    await controller.connect();
    expect(controller.isConnected, isTrue);
    expect(controller.preferredSurfaceMode, CallSurfaceMode.audioStage);
    expect(controller.capabilities.canToggleVideo, isFalse);
    expect(mic.started, isTrue);
    expect(out.started, isTrue);

    // Outgoing mic PCM forwards when unmuted and drops when muted.
    final pcmFrame = Uint8List.fromList([0, 16, 0, 16]);
    mic.controller.add(pcmFrame);
    await Future<void>.delayed(Duration.zero);
    expect(channel.outbound.length, 1);

    await controller.toggleMic();
    expect(controller.isMicEnabled, isFalse);
    mic.controller.add(pcmFrame);
    await Future<void>.delayed(Duration.zero);
    expect(channel.outbound.length, 1);

    // Incoming events update phase, captions, tools, and audio playback.
    channel.inbound.add(jsonEncode({'type': 'heard', 'text': 'Hello Ino'}));
    channel.inbound.add(jsonEncode({'type': 'state', 'state': 'speaking'}));
    channel.inbound.add(jsonEncode({'type': 'reply', 'text': 'Hi there!'}));
    channel.inbound.add(
      jsonEncode({
        'type': 'tool',
        'callId': 't1',
        'name': 'memory_recall',
        'status': 'done',
        'label': 'Checked memory',
      }),
    );
    channel.inbound.add(pcmFrame);
    await Future<void>.delayed(Duration.zero);

    expect(controller.inoPhase, CallAgentPhase.speaking);
    expect(controller.captions.length, 2);
    expect(controller.captions.first.speaker, 'You');
    expect(controller.captions.last.text, 'Hi there!');
    expect(controller.activeTools.single.label, 'Checked memory');
    expect(out.pushed.length, 1);

    // Interrupt sends wire interrupt frame, marks active caption final with em-dash, and flushes output.
    final outboundBeforeInterrupt = channel.outbound.length;
    await controller.sendInterrupt();
    expect(controller.inoPhase, CallAgentPhase.listening);
    expect(out.flushCount, 1);
    expect(channel.outbound.length, outboundBeforeInterrupt + 1);
    expect(
      jsonDecode(channel.outbound.last as String),
      {'type': 'interrupt'},
    );
    expect(controller.captions.last.isFinal, isTrue);
    expect(controller.captions.last.text, 'Hi there!—');

    await controller.toggleSpeakerMute();
    expect(controller.isSpeakerMuted, isTrue);
    expect(out.flushCount, 2);
    channel.inbound.add(pcmFrame);
    await Future<void>.delayed(Duration.zero);
    expect(out.pushed.length, 1);

    await controller.disconnect();
    controller.dispose();
    expect(controller.isConnected, isFalse);
    expect(mic.stopped, isTrue);
    expect(out.stopped, isTrue);
  });
}

class _FakeRemoteHuman implements RemoteParticipant {
  @override
  ParticipantKind get kind => ParticipantKind.STANDARD;

  @override
  String get identity => 'alice';

  @override
  String get name => 'Alice';

  @override
  dynamic noSuchMethod(Invocation invocation) => super.noSuchMethod(invocation);
}
