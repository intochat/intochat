import 'dart:convert';

import 'package:http/http.dart' as http;

import '../core/ui_client.dart';
import 'direct_webrtc_voice_controller.dart';

/// Parsed launch transport returned by `POST /ai/calls/start`.
enum CallLaunchKind {
  websocketTalk,
  peerRoom,
  directWebRtc,
  unavailable,
  unknown,
}

/// Server-computed plan returned by `POST /ai/calls/start`.
final class CallLaunchPlan {
  const CallLaunchPlan({
    required this.kind,
    this.directWebRtc,
    this.webSocketUrl,
    this.roomId,
    this.includeIno = true,
    this.unavailableReason,
    this.videoEnabled = false,
  });

  final String kind;
  final RealtimeWebRtcTicket? directWebRtc;
  final String? webSocketUrl;
  final String? roomId;
  final bool includeIno;
  final String? unavailableReason;
  final bool videoEnabled;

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
    final direct = json['directWebRtc'];
    return CallLaunchPlan(
      kind: json['kind'] as String? ?? 'unavailable',
      directWebRtc: direct is Map<String, dynamic>
          ? RealtimeWebRtcTicket.fromJson(direct)
          : null,
      webSocketUrl: json['webSocketUrl'] as String?,
      roomId: json['roomId'] as String?,
      includeIno: json['includeIno'] as bool? ?? true,
      unavailableReason: json['unavailableReason'] as String?,
      videoEnabled: json['videoEnabled'] as bool? ?? false,
    );
  }
}

/// Shareable guest invite returned by `POST /ai/calls/{roomId}/invite`.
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

/// LiveKit room join credentials returned by `POST /ai/calls/join`.
final class RoomJoinTicket {
  const RoomJoinTicket({
    required this.serverUrl,
    required this.token,
    required this.roomName,
    required this.participantIdentity,
    this.agentDispatched = false,
    this.agentDispatchError,
  });

  final String serverUrl;
  final String token;
  final String roomName;
  final String participantIdentity;
  final bool agentDispatched;
  final String? agentDispatchError;

  factory RoomJoinTicket.fromJson(Map<String, dynamic> json) {
    return RoomJoinTicket(
      serverUrl: json['serverUrl'] as String,
      token: json['token'] as String,
      roomName: json['roomName'] as String,
      participantIdentity: json['participantIdentity'] as String,
      agentDispatched: json['agentDispatched'] as bool? ?? false,
      agentDispatchError: json['agentDispatchError'] as String?,
    );
  }
}

/// HTTP client for IntoChat.OS `/ai/calls/*` endpoints.
final class CallApi {
  CallApi({
    required this.baseUri,
    http.Client? client,
    Map<String, String>? headers,
    this._uiClient,
  })  : _client = client ?? http.Client(),
        _headers = headers ?? const {};

  /// Preferred constructor: reuses [IntoChatOSUiClient]'s authenticated `_request` pipeline.
  factory CallApi.fromUiClient(IntoChatOSUiClient uiClient) =>
      CallApi(baseUri: uiClient.baseUri, uiClient: uiClient);

  final Uri baseUri;
  final http.Client _client;
  final Map<String, String> _headers;
  final IntoChatOSUiClient? _uiClient;

  Future<RealtimeWebRtcTicket> mintRealtimeSession({
    String? voice,
    String? instructions,
  }) async {
    if (_uiClient != null) {
      final json = await _uiClient.mintRealtimeSession(
        voice: voice,
        instructions: instructions,
      );
      return RealtimeWebRtcTicket.fromJson(json);
    }

    final uri = baseUri.resolve('/ai/calls/realtime-session');
    final resp = await _client.post(
      uri,
      headers: {'Content-Type': 'application/json', ..._headers},
      body: jsonEncode({
        if (voice != null && voice.isNotEmpty) 'voice': voice,
        if (instructions != null && instructions.isNotEmpty)
          'instructions': instructions,
      }),
    );

    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw StateError(
        'POST /ai/calls/realtime-session failed: ${resp.statusCode} ${resp.body}',
      );
    }

    return RealtimeWebRtcTicket.fromJson(
      jsonDecode(resp.body) as Map<String, dynamic>,
    );
  }

  Future<CallLaunchPlan> startCall({
    required String conversationId,
    String? mode,
    bool includeIno = true,
    String? roomId,
    bool videoEnabled = false,
  }) async {
    if (_uiClient != null) {
      final json = await _uiClient.startCall(
        conversationId: conversationId,
        mode: mode,
        includeIno: includeIno,
        roomId: roomId,
        videoEnabled: videoEnabled,
      );
      return CallLaunchPlan.fromJson(json);
    }

    final uri = baseUri.resolve('/ai/calls/start');
    final resp = await _client.post(
      uri,
      headers: {'Content-Type': 'application/json', ..._headers},
      body: jsonEncode({
        'conversationId': conversationId,
        if (mode != null && mode.isNotEmpty) 'mode': mode,
        'includeIno': includeIno,
        if (roomId != null && roomId.isNotEmpty) 'roomId': roomId,
        'videoEnabled': videoEnabled,
      }),
    );

    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw StateError(
        'POST /ai/calls/start failed: ${resp.statusCode} ${resp.body}',
      );
    }

    return CallLaunchPlan.fromJson(
      jsonDecode(resp.body) as Map<String, dynamic>,
    );
  }

  Future<RoomJoinTicket> joinCall({
    required String roomId,
    required String conversationId,
    String? displayName,
    bool? includeIno,
  }) async {
    if (_uiClient != null) {
      final json = await _uiClient.joinCall(
        roomId: roomId,
        conversationId: conversationId,
        displayName: displayName,
        includeIno: includeIno,
      );
      return RoomJoinTicket.fromJson(json);
    }

    final uri = baseUri.resolve('/ai/calls/join');
    final resp = await _client.post(
      uri,
      headers: {'Content-Type': 'application/json', ..._headers},
      body: jsonEncode({
        'roomId': roomId,
        'conversationId': conversationId,
        if (displayName != null && displayName.isNotEmpty)
          'displayName': displayName,
        'includeIno': ?includeIno,
      }),
    );

    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw StateError(
        'POST /ai/calls/join failed: ${resp.statusCode} ${resp.body}',
      );
    }

    return RoomJoinTicket.fromJson(
      jsonDecode(resp.body) as Map<String, dynamic>,
    );
  }

  Future<void> leaveCall({required String roomId}) async {
    if (_uiClient != null) {
      await _uiClient.leaveCall(roomId: roomId);
      return;
    }

    final uri = baseUri.resolve('/ai/calls/leave');
    final resp = await _client.post(
      uri,
      headers: {'Content-Type': 'application/json', ..._headers},
      body: jsonEncode({'roomId': roomId}),
    );

    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw StateError(
        'POST /ai/calls/leave failed: ${resp.statusCode} ${resp.body}',
      );
    }
  }

  Future<CallInviteTicket> createInvite({
    required String roomId,
    required String conversationId,
    int ttlMinutes = 120,
  }) async {
    if (_uiClient != null) {
      final json = await _uiClient.createInvite(
        roomId: roomId,
        conversationId: conversationId,
        ttlMinutes: ttlMinutes,
      );
      return CallInviteTicket.fromJson(json);
    }

    final uri = baseUri.resolve('/ai/calls/${Uri.encodeComponent(roomId)}/invite');
    final resp = await _client.post(
      uri,
      headers: {'Content-Type': 'application/json', ..._headers},
      body: jsonEncode({
        'conversationId': conversationId,
        'ttlMinutes': ttlMinutes,
      }),
    );

    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw StateError(
        'POST /ai/calls/$roomId/invite failed: ${resp.statusCode} ${resp.body}',
      );
    }

    return CallInviteTicket.fromJson(
      jsonDecode(resp.body) as Map<String, dynamic>,
    );
  }
}
