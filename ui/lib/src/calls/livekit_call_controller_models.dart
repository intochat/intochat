part of 'livekit_call_controller.dart';

const String kCollabTopic = 'intochat.collab';

const String kRemoteControlTopic = 'intochat.remote_control';

class CollabCursor {
  const CollabCursor({
    required this.identity,
    required this.displayName,
    required this.nx,
    required this.ny,
    required this.updatedAt,
  });

  final String identity;
  final String displayName;
  final double nx;
  final double ny;
  final DateTime updatedAt;
}

class CollabPing {
  const CollabPing({
    required this.identity,
    required this.displayName,
    required this.nx,
    required this.ny,
    required this.createdAt,
  });

  final String identity;
  final String displayName;
  final double nx;
  final double ny;
  final DateTime createdAt;
}

class InoActionProposal {
  const InoActionProposal({
    required this.actionId,
    required this.label,
    required this.nx,
    required this.ny,
  });

  final String actionId;
  final String label;
  final double nx;
  final double ny;
}

const String kInoCallEventsTopic = 'ino.call.events';

const String kInoCallControlTopic = 'ino.call.control';

const String kLiveKitTranscriptionTopic = 'lk.transcription';

bool isInoParticipant(Participant participant) =>
    roleOf(participant) == CallParticipantRole.assistant;

bool isInoIdentity(String identity) =>
    identity == 'agent-ino' || identity.startsWith('agent-');

typedef CallDataPublisher = Future<void> Function(
  List<int> data, {
  String? topic,
  bool? reliable,
});
