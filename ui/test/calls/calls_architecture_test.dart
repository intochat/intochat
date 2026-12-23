import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/calls/calls.dart';

final class _FakeCallSession implements CallSession {
  _FakeCallSession(CallState initial) : _state = ValueNotifier(initial);

  final ValueNotifier<CallState> _state;
  bool _disposed = false;
  bool interrupted = false;
  bool disconnected = false;

  @override
  ValueListenable<CallState> get state => _state;

  @override
  bool get isDisposed => _disposed;

  @override
  Future<void> toggleMic() async {
    _state.value = _state.value.copyWith(micEnabled: !_state.value.micEnabled);
  }

  @override
  Future<void> toggleSpeakerMute() async {
    _state.value = _state.value.copyWith(
      speakerMuted: !_state.value.speakerMuted,
    );
  }

  @override
  Future<void> toggleCamera() async {
    _state.value = _state.value.copyWith(
      cameraEnabled: !_state.value.cameraEnabled,
    );
  }

  @override
  Future<void> toggleScreenShare({
    String? sourceId,
    bool captureAudio = true,
  }) async {
    _state.value = _state.value.copyWith(
      screenSharing: !_state.value.screenSharing,
    );
  }

  @override
  Future<void> interruptAssistant() async {
    interrupted = true;
  }

  @override
  Future<void> summonIno() async {}

  @override
  void clearError() {
    _state.value = _state.value.copyWith(clearError: true);
  }

  @override
  Future<void> disconnect() async {
    disconnected = true;
    _state.value = _state.value.copyWith(phase: CallPhase.ended);
  }

  @override
  void dispose() {
    if (_disposed) return;
    _disposed = true;
    _state.dispose();
  }
}

void main() {
  group('CallTurnPolicy', () {
    test('resolves participant roles without LiveKit types', () {
      expect(
        resolveParticipantRole(identity: 'agent-ino'),
        ParticipantRole.assistant,
      );
      expect(
        resolveParticipantRole(identity: 'agent-scribe-1'),
        ParticipantRole.scribe,
      );
      expect(
        resolveParticipantRole(identity: 'alice', roleAttribute: 'assistant'),
        ParticipantRole.assistant,
      );
      expect(
        resolveParticipantRole(identity: 'alice'),
        ParticipantRole.human,
      );
    });

    test('resolves Ino control action for speaking and summon states', () {
      expect(
        resolveInoControl(
          audience: CallAudience.directIno,
          isInoSpeaking: true,
          canInterrupt: true,
        ),
        isA<InterruptInoControl>(),
      );
      expect(
        resolveInoControl(
          audience: CallAudience.humansOnly,
          isInoSpeaking: false,
          canInterrupt: false,
          canSummonIno: true,
        ),
        isA<SummonInoControl>(),
      );
    });
  });

  group('CallStageView', () {
    testWidgets('renders state and toggles mic cleanly', (tester) async {
      final session = _FakeCallSession(
        const CallState(
          callTitle: 'Design Sync',
          phase: CallPhase.connected,
          includeIno: true,
          agentPhase: CallAgentPhase.speaking,
          captions: [
            CallCaption(
              turnId: '1',
              speaker: 'Ino',
              text: 'Ready to review.',
              isFinal: true,
            ),
          ],
        ),
      );
      addTearDown(session.dispose);

      await tester.pumpWidget(
        MaterialApp(home: CallStageView(session: session)),
      );

      expect(find.text('Design Sync'), findsOneWidget);
      expect(find.text('Ino: Ready to review.'), findsOneWidget);

      await tester.tap(find.byTooltip('Mute microphone'));
      await tester.pump();
      expect(session.state.value.micEnabled, isFalse);

      await tester.tap(find.byTooltip('Interrupt Ino'));
      await tester.pump();
      expect(session.interrupted, isTrue);
    });
  });
}
