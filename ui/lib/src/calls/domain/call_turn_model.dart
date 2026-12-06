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
}) {
  if (audience == CallAudience.humansOnly) {
    return const NoInoControl();
  }
  if (canInterrupt && isInoSpeaking) {
    return const InterruptInoControl();
  }
  if (audience == CallAudience.groupWithIno && canPushToAsk) {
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
