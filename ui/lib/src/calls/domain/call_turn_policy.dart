import 'call_state.dart';

const String kAssistantIdentity = 'agent-ino';

ParticipantRole resolveParticipantRole({
  required String identity,
  String? roleAttribute,
  bool isAgentKind = false,
}) {
  final raw = roleAttribute?.trim().toLowerCase();
  if (raw == 'assistant') return ParticipantRole.assistant;
  if (raw == 'scribe') return ParticipantRole.scribe;
  if (identity == kAssistantIdentity) return ParticipantRole.assistant;
  if (identity.startsWith('agent-scribe-')) return ParticipantRole.scribe;
  if (isAgentKind && identity.startsWith('agent-')) {
    return ParticipantRole.scribe;
  }
  return ParticipantRole.human;
}

enum CallAudience { directIno, groupWithIno, humansOnly }

sealed class InoControlAction {
  const InoControlAction();
}

final class NoInoControl extends InoControlAction {
  const NoInoControl();
}

final class InterruptInoControl extends InoControlAction {
  const InterruptInoControl();
}

final class SummonInoControl extends InoControlAction {
  const SummonInoControl();
}

CallAudience resolveCallAudience({
  required bool hasIno,
  required int remoteHumanCount,
}) {
  if (!hasIno) return CallAudience.humansOnly;
  return remoteHumanCount > 0
      ? CallAudience.groupWithIno
      : CallAudience.directIno;
}

InoControlAction resolveInoControl({
  required CallAudience audience,
  required bool isInoSpeaking,
  required bool canInterrupt,
  bool canSummonIno = false,
}) {
  if (audience == CallAudience.humansOnly) {
    return canSummonIno ? const SummonInoControl() : const NoInoControl();
  }
  if (isInoSpeaking && canInterrupt) {
    return const InterruptInoControl();
  }
  return const NoInoControl();
}

bool isBenignInoError(String message) {
  final lower = message.toLowerCase();
  return lower.contains('no active response found') ||
      lower.contains('response_cancel_not_active');
}
