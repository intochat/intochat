import 'package:livekit_client/livekit_client.dart';

enum CallParticipantRole {
  human,

  assistant,

  scribe,
}

const String kAssistantIdentity = 'agent-ino';

CallParticipantRole roleOf(Participant participant) {
  String? raw;
  try {
    raw = participant.attributes['intoChat.role']?.trim().toLowerCase();
  } catch (_) {
    raw = null;
  }
  if (raw == 'assistant') return CallParticipantRole.assistant;
  if (raw == 'scribe') return CallParticipantRole.scribe;

  final identity = participant.identity;
  if (identity == kAssistantIdentity) return CallParticipantRole.assistant;
  if (identity.startsWith('agent-scribe-')) return CallParticipantRole.scribe;

  ParticipantKind kind;
  try {
    kind = participant.kind;
  } catch (_) {
    kind = ParticipantKind.STANDARD;
  }
  if (kind == ParticipantKind.AGENT) {
    return identity.startsWith('agent-')
        ? CallParticipantRole.scribe
        : CallParticipantRole.human;
  }
  return CallParticipantRole.human;
}

enum CallAudience {
  directIno,

  groupWithIno,

  humansOnly,
}

sealed class InoControlAction {
  const InoControlAction();
}

final class NoInoControl extends InoControlAction {
  const NoInoControl();
}

final class InterruptInoControl extends InoControlAction {
  const InterruptInoControl();
}

final class PushToAskInoControl extends InoControlAction {
  const PushToAskInoControl({required this.active});

  final bool active;
}

final class SummonInoControl extends InoControlAction {
  const SummonInoControl();
}

CallAudience resolveCallAudience({
  required bool hasIno,
  required int remoteHumanCount,
}) {
  if (!hasIno) {
    return CallAudience.humansOnly;
  }
  return remoteHumanCount > 0
      ? CallAudience.groupWithIno
      : CallAudience.directIno;
}

InoControlAction resolveInoControl({
  required CallAudience audience,
  required bool isInoSpeaking,
  required bool canInterrupt,
  required bool canPushToAsk,
  required bool pushToAskActive,
  bool canAnswer = true,
  bool canSummonIno = false,
}) {
  if (audience == CallAudience.humansOnly || !canAnswer) {
    return canSummonIno ? const SummonInoControl() : const NoInoControl();
  }
  if (isInoSpeaking && canInterrupt) {
    return const InterruptInoControl();
  }
  if (audience == CallAudience.groupWithIno && !isInoSpeaking && canPushToAsk) {
    return PushToAskInoControl(active: pushToAskActive);
  }
  return const NoInoControl();
}

bool isBenignInoError(String message) {
  final lower = message.toLowerCase();
  return lower.contains('no active response found') ||
      lower.contains('response_cancel_not_active');
}
