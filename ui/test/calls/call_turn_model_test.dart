import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/calls/domain/call_turn_model.dart';

void main() {
  group('resolveCallAudience', () {
    test('returns humansOnly when Ino is not in the call', () {
      expect(
        resolveCallAudience(hasIno: false, remoteHumanCount: 0),
        CallAudience.humansOnly,
      );
      expect(
        resolveCallAudience(hasIno: false, remoteHumanCount: 2),
        CallAudience.humansOnly,
      );
    });

    test('returns directIno for 1:1 call with Ino', () {
      expect(
        resolveCallAudience(hasIno: true, remoteHumanCount: 0),
        CallAudience.directIno,
      );
    });

    test('returns groupWithIno when other humans are in the call', () {
      expect(
        resolveCallAudience(hasIno: true, remoteHumanCount: 1),
        CallAudience.groupWithIno,
      );
    });
  });

  group('resolveInoControl', () {
    test('hides Ask Ino in 1:1 direct Ino call when idle', () {
      final action = resolveInoControl(
        audience: CallAudience.directIno,
        isInoSpeaking: false,
        canInterrupt: true,
        canPushToAsk: true,
        pushToAskActive: false,
      );
      expect(action, isA<NoInoControl>());
    });

    test('renders InterruptInoControl whenever Ino is speaking and canInterrupt is true', () {
      final directSpeaking = resolveInoControl(
        audience: CallAudience.directIno,
        isInoSpeaking: true,
        canInterrupt: true,
        canPushToAsk: true,
        pushToAskActive: false,
      );
      expect(directSpeaking, isA<InterruptInoControl>());

      final groupSpeaking = resolveInoControl(
        audience: CallAudience.groupWithIno,
        isInoSpeaking: true,
        canInterrupt: true,
        canPushToAsk: true,
        pushToAskActive: false,
      );
      expect(groupSpeaking, isA<InterruptInoControl>());

      final cannotInterrupt = resolveInoControl(
        audience: CallAudience.directIno,
        isInoSpeaking: true,
        canInterrupt: false,
        canPushToAsk: false,
        pushToAskActive: false,
      );
      expect(cannotInterrupt, isA<NoInoControl>());
    });

    test('shows PushToAsk in group call with Ino when not speaking', () {
      final action = resolveInoControl(
        audience: CallAudience.groupWithIno,
        isInoSpeaking: false,
        canInterrupt: true,
        canPushToAsk: true,
        pushToAskActive: true,
      );
      expect(action, isA<PushToAskInoControl>());
      expect((action as PushToAskInoControl).active, isTrue);
    });

    test(
      'offers Invite Ino to a host when the room has humans but no assistant',
      () {
        final action = resolveInoControl(
          audience: CallAudience.humansOnly,
          isInoSpeaking: false,
          canInterrupt: false,
          canPushToAsk: false,
          pushToAskActive: false,
          canSummonIno: true,
        );
        expect(action, isA<SummonInoControl>());
      },
    );

    test('offers Invite Ino when the assistant present is only a scribe', () {
      // A caption-only agent is in the room, so the audience is groupWithIno, but it cannot
      // answer: the one useful control is Invite Ino, for any participant.
      final action = resolveInoControl(
        audience: CallAudience.groupWithIno,
        isInoSpeaking: false,
        canInterrupt: false,
        canPushToAsk: false,
        pushToAskActive: false,
        canAnswer: false,
        canSummonIno: true,
      );
      expect(action, isA<SummonInoControl>());
    });

    test('never offers Invite Ino or Ask Ino without the host right', () {
      final action = resolveInoControl(
        audience: CallAudience.humansOnly,
        isInoSpeaking: false,
        canInterrupt: false,
        canPushToAsk: false,
        pushToAskActive: false,
        canSummonIno: false,
      );
      expect(action, isA<NoInoControl>());
    });
  });

  group('isBenignInoError', () {
    test('filters benign realtime cancel races', () {
      expect(
        isBenignInoError('Cancellation failed: no active response found'),
        isTrue,
      );
      expect(isBenignInoError('response_cancel_not_active'), isTrue);
      expect(isBenignInoError('Upstream audio disconnected'), isFalse);
    });
  });
}
