import '../../core/ui_client.dart';

enum CallLaunchKind { websocketTalk, peerRoom, unavailable, unknown }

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
    'unavailable' => CallLaunchKind.unavailable,
    _ => CallLaunchKind.unknown,
  };

  factory CallLaunchPlan.fromJson(Map<String, dynamic> json) => CallLaunchPlan(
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

  factory RoomJoinTicket.fromJson(Map<String, dynamic> json) => RoomJoinTicket(
    serverUrl: json['serverUrl'] as String? ?? json['url'] as String? ?? '',
    token: json['token'] as String? ?? '',
    roomName: json['roomName'] as String? ?? '',
    participantIdentity: json['participantIdentity'] as String? ?? '',
    agentDispatched: json['agentDispatched'] as bool? ?? false,
    agentDispatchError: json['agentDispatchError'] as String?,
    hostBrain: json['hostBrain'] as String?,
    conversationBrain: json['conversationBrain'] as String?,
    canSummonIno: json['canSummonIno'] as bool? ?? false,
  );
}

final class CallGateway {
  const CallGateway(this._ui);

  final IntoChatOSUiClient _ui;

  Future<CallLaunchPlan> startCall({
    required String conversationId,
    String? mode,
    bool includeIno = true,
    String? roomId,
    bool videoEnabled = false,
    String? hostBrain,
  }) async => CallLaunchPlan.fromJson(
    await _ui.startCall(
      conversationId: conversationId,
      mode: mode,
      includeIno: includeIno,
      roomId: roomId,
      videoEnabled: videoEnabled,
      hostBrain: hostBrain,
    ),
  );

  Future<RoomJoinTicket> joinCall({
    required String roomId,
    required String conversationId,
    String? displayName,
    bool? includeIno,
    String? hostBrain,
    String? conversationHost,
  }) async => RoomJoinTicket.fromJson(
    await _ui.joinCall(
      roomId: roomId,
      conversationId: conversationId,
      displayName: displayName,
      includeIno: includeIno,
      hostBrain: hostBrain,
      conversationHost: conversationHost,
    ),
  );

  Future<RoomJoinTicket> joinByInvite({
    required String inviteCode,
    String? displayName,
  }) async => RoomJoinTicket.fromJson(
    await _ui.joinByInvite(
      inviteCode: inviteCode,
      displayName: displayName,
    ),
  );

  Future<void> leaveCall({
    required String roomId,
    String? hostBrain,
    String? conversationHost,
    String? conversationId,
  }) => _ui.leaveCall(
    roomId: roomId,
    hostBrain: hostBrain,
    conversationHost: conversationHost,
    conversationId: conversationId,
  );

  Future<void> summonIno({
    required String roomId,
    String? hostBrain,
    String? conversationHost,
    String? conversationId,
  }) async {
    await _ui.summonIno(roomId: roomId, hostBrain: hostBrain);
  }
}
