import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_session_controller.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_stage_view.dart';
import 'package:intochat_os_flutter_shell/src/widgets/ino/ino_orb_v2.dart';
import 'package:livekit_client/livekit_client.dart';

class _FakeCallSessionController extends ChangeNotifier
    implements CallSessionController {
  _FakeCallSessionController({
    this.captions = const <CallCaptionEntry>[],
  });

  @override
  CallAgentPhase get inoPhase => CallAgentPhase.listening;

  @override
  final List<CallCaptionEntry> captions;

  @override
  List<CallToolActivity> get activeTools => const <CallToolActivity>[];

  @override
  bool get isDisposed => false;

  @override
  bool get agentDispatched => true;

  int interruptCount = 0;

  @override
  String get callTitle => 'Ino';
  @override
  String? get roomId => 'room-1';
  @override
  String get conversationId => 'main';
  @override
  bool get isConnected => true;
  @override
  bool get isConnecting => false;
  @override
  bool get isReconnecting => false;
  @override
  DateTime? get connectedAt => DateTime.now();
  @override
  Duration get elapsed => const Duration(seconds: 12);
  @override
  bool get isMicEnabled => true;
  @override
  bool get isSpeakerMuted => false;
  @override
  bool get isCameraEnabled => false;
  @override
  bool get canPlaybackAudio => true;
  @override
  bool get includeIno => true;
  @override
  String? get agentDispatchError => null;
  @override
  String? get inoError => null;
  @override
  bool get isInoConnected => true;
  @override
  String? get inoState => 'listening';
  @override
  bool get pushToAskActive => false;
  @override
  bool get canSummonIno => false;
  @override
  String? get error => null;
  @override
  CallSurfaceMode get preferredSurfaceMode => CallSurfaceMode.audioStage;
  @override
  bool get hasAnyActiveVideo => false;
  @override
  int get localTrackPublishRevision => 0;
  @override
  double get localAudioLevel => 0.35;
  @override
  double get remoteAudioLevel => 0.1;
  @override
  Room? get liveKitRoom => null;
  @override
  LocalParticipant? get localParticipant => null;
  @override
  List<RemoteParticipant> get remoteParticipants => const [];
  @override
  List<Participant> get allParticipants => const [];
  @override
  CallDeviceCapabilities get capabilities => const CallDeviceCapabilities(
    canSelectMic: false,
    canSelectSpeaker: false,
    canSelectCamera: false,
    canToggleVideo: false,
    canInvite: false,
    canPushToAsk: false,
    canInterrupt: true,
    canAnswer: false,
  );

  @override
  void clearError() {}
  @override
  Future<void> disconnect() async {}
  @override
  Future<void> enableAudioPlayback() async {}
  @override
  Future<void> sendInterrupt() async {
    interruptCount++;
  }
  @override
  Future<void> sendPushToAsk({bool active = true}) async {}
  @override
  Future<void> summonIno() async {}
  @override
  Future<void> toggleCamera() async {}
  @override
  Future<void> toggleMic() async {}
  @override
  Future<void> toggleSpeakerMute() async {}
}

void main() {
  testWidgets(
    'CallStageView renders full-bleed #272729 voice stage with centered InoOrbV2, live captions ON by default, and 44x44 circular controls',
    (tester) async {
      tester.view.physicalSize = const Size(960, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final session = _FakeCallSessionController(
        captions: const [
          CallCaptionEntry(
            turnId: 't1',
            speaker: 'Ino',
            text: 'Ready when you are.',
            isFinal: true,
          ),
        ],
      );
      addTearDown(session.dispose);

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: CallStageView(session: session, includeIno: true),
        ),
      );
      await tester.pump(const Duration(milliseconds: 50));

      // Full-bleed #272729 background on voice stage
      final stageMaterial = tester.widget<Material>(
        find
            .descendant(
              of: find.byType(CallStageView),
              matching: find.byType(Material),
            )
            .first,
      );
      expect(stageMaterial.color, const Color(0xFF272729));

      // Centered InoOrbV2
      expect(find.byType(InoOrbV2), findsOneWidget);

      // Live captions / transcript ON by default
      expect(
        find.byKey(const ValueKey('call-transcript-rail')),
        findsOneWidget,
      );
      expect(find.text('Ready when you are.'), findsWidgets);

      // 44x44px circular controls
      final micControl = find.byKey(const ValueKey('call-mic-control'));
      final leaveControl = find.byKey(const ValueKey('call-leave-control'));
      expect(tester.getSize(micControl), const Size(44, 44));
      expect(tester.getSize(leaveControl), const Size(44, 44));
    },
  );

  testWidgets(
    'CallStageView shows translucent takeover ribbon when Ino controls an app and invokes Take over',
    (tester) async {
      tester.view.physicalSize = const Size(960, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final session = _FakeCallSessionController();
      addTearDown(session.dispose);
      var tookOver = false;

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: CallStageView(
            session: session,
            includeIno: true,
            activeControlLabel: 'ArtCraft',
            onTakeOver: () => tookOver = true,
          ),
        ),
      );
      await tester.pump(const Duration(milliseconds: 50));

      expect(find.byKey(const ValueKey('ino-takeover-ribbon')), findsOneWidget);
      expect(find.text('Ino is editing ArtCraft · '), findsOneWidget);
      expect(find.text('Take over'), findsOneWidget);

      await tester.tap(find.byKey(const ValueKey('ino-takeover-button')));
      await tester.pump();
      expect(tookOver, isTrue);
    },
  );
}
