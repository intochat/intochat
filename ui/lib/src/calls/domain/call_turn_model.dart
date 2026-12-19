import 'package:livekit_client/livekit_client.dart';

/// What a call participant is for. The join token carries this as `intoChat.role`; older tokens
/// are recognised by the exact agent identity, never by an `agent-` prefix.
enum CallParticipantRole {
  /// A person on a device.
  human,

  /// The assistant participants can talk to.
  assistant,

  /// A transcription-only agent that joins when the assistant is not in the room.
  scribe,
}

/// The identity of the product assistant (the kernel joins it as `agent-${DefaultAgentId}`).
const String kAssistantIdentity = 'agent-ino';

CallParticipantRole roleOf(Participant participant) {
  String? raw;
  try {
    raw = participant.attributes['intoChat.role']?.trim().toLowerCase();
  } catch (_) {
    raw = null; // test doubles may not implement the attributes map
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

/// Pure domain model for Ino voice call audience and contextual turn controls.
///
/// Keeps room-mode rules (1:1 with Ino vs. group call with humans + Ino)
/// decoupled from LiveKit transport and Flutter widgets.
enum CallAudience {
  /// Direct 1:1 call between the local user and Ino (VAD handles turn-taking).
  directIno,

  /// Multi-human call that also includes Ino (Push-to-Ask prevents Ino from
  /// interrupting human-to-human conversation).
  groupWithIno,

  /// Call with only humans (no Ino controls shown).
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

/// The room has humans but no assistant; only the call host may bring Ino in.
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
  // No assistant in the room at all, or an assistant that is only a scribe: the one useful action
  // is to ask the host's assistant in. Nobody can ask a question of a room that cannot answer.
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

/// Returns true for benign realtime race messages (e.g. cancelling a response
/// that already finished) that should not flip the call HUD into an error state.
bool isBenignInoError(String message) {
  final lower = message.toLowerCase();
  return lower.contains('no active response found') ||
      lower.contains('response_cancel_not_active');
}
