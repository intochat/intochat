part of 'call_api.dart';

enum CallLaunchKind {
  websocketTalk,
  peerRoom,
  directWebRtc,
  unavailable,
  unknown,
}

final class CallLaunchPlan {
  const CallLaunchPlan({
    required this.kind,
    this.webSocketUrl,
    this.roomId,
    this.includeIno = true,
    this.unavailableReason,
    this.videoEnabled = false,
    this.hostBrain,
    this.conversationBrain,
  });

  final String kind;
  final String? webSocketUrl;
  final String? roomId;
  final bool includeIno;
  final String? unavailableReason;
  final bool videoEnabled;

  final String? hostBrain;

  final String? conversationBrain;

  CallLaunchKind get launchKind => switch (kind.trim().toLowerCase()) {
    'websocket_talk' => CallLaunchKind.websocketTalk,
    'peer_room' => CallLaunchKind.peerRoom,
    'direct_webrtc' => CallLaunchKind.directWebRtc,
    'unavailable' => CallLaunchKind.unavailable,
    _ => CallLaunchKind.unknown,
  };

  bool get isPeerRoom => launchKind == CallLaunchKind.peerRoom;
  bool get isDirectWebRtc => launchKind == CallLaunchKind.directWebRtc;

  factory CallLaunchPlan.fromJson(Map<String, dynamic> json) {
    return CallLaunchPlan(
      kind: json['kind'] as String? ?? 'unavailable',
      webSocketUrl: json['webSocketUrl'] as String?,
      roomId: json['roomId'] as String?,
      includeIno: json['includeIno'] as bool? ?? true,
      unavailableReason: json['unavailableReason'] as String?,
      videoEnabled: json['videoEnabled'] as bool? ?? false,
      hostBrain: json['hostBrain'] as String?,
      conversationBrain: json['conversationBrain'] as String?,
    );
  }
}

final class CallInviteTicket {
  const CallInviteTicket({
    required this.roomId,
    required this.inviteCode,
    required this.joinPath,
    required this.expiresAtUtc,
  });

  final String roomId;
  final String inviteCode;
  final String joinPath;
  final DateTime expiresAtUtc;

  factory CallInviteTicket.fromJson(Map<String, dynamic> json) {
    return CallInviteTicket(
      roomId: json['roomId'] as String,
      inviteCode: json['inviteCode'] as String,
      joinPath: json['joinPath'] as String,
      expiresAtUtc: DateTime.parse(json['expiresAtUtc'] as String),
    );
  }
}

final class RoomJoinTicket {
  const RoomJoinTicket({
    required this.serverUrl,
    required this.token,
    required this.roomName,
    required this.participantIdentity,
    this.agentDispatched = false,
    this.agentDispatchError,
    this.hostBrain,
    this.conversationBrain,
    this.canSummonIno = false,
  });

  final String serverUrl;
  final String token;
  final String roomName;
  final String participantIdentity;
  final bool agentDispatched;
  final String? agentDispatchError;

  final String? hostBrain;

  final String? conversationBrain;

  final bool canSummonIno;

  factory RoomJoinTicket.fromJson(Map<String, dynamic> json) {
    return RoomJoinTicket(
      serverUrl: json['serverUrl'] as String,
      token: json['token'] as String,
      roomName: json['roomName'] as String,
      participantIdentity: json['participantIdentity'] as String,
      agentDispatched: json['agentDispatched'] as bool? ?? false,
      agentDispatchError: json['agentDispatchError'] as String?,
      hostBrain: json['hostBrain'] as String?,
      conversationBrain: json['conversationBrain'] as String?,
      canSummonIno: json['canSummonIno'] as bool? ?? false,
    );
  }
}

final class CallDispatchResult {
  const CallDispatchResult({required this.dispatched, this.error});

  final bool dispatched;
  final String? error;

  factory CallDispatchResult.fromJson(Map<String, dynamic> json) {
    return CallDispatchResult(
      dispatched: json['dispatched'] as bool? ?? false,
      error: json['error'] as String?,
    );
  }
}

final class CallTranscriptLine {
  const CallTranscriptLine({
    required this.speaker,
    required this.text,
    this.at,
    this.speakerId,
    this.turnId,
    this.isFinal = true,
  });

  final String speaker;
  final String text;
  final String? at;

  final String? speakerId;
  final String? turnId;

  final bool isFinal;

  factory CallTranscriptLine.fromJson(Map<String, dynamic> json) {
    final speaker = (json['speaker'] as String?)?.trim();
    final text = (json['text'] as String?) ?? '';
    return CallTranscriptLine(
      speaker: speaker == null || speaker.isEmpty ? 'Participant' : speaker,
      text: text,
      at: json['at'] as String?,
      speakerId: json['speakerId'] as String?,
      turnId: json['turnId'] as String?,
      isFinal: json['isFinal'] as bool? ?? true,
    );
  }
}
