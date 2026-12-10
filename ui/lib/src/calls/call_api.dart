import 'dart:convert';

import 'package:http/http.dart' as http;

import '../core/ui_client.dart';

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

  /// The brain that hosts and pays for the call (the caller's brain).
  final String? hostBrain;

  /// The brain that hosts the conversation the call belongs to (may be a friend's).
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

  /// The brain that hosts the call room (the caller's brain).
  final String? hostBrain;

  /// The brain that hosts the conversation the call belongs to.
  final String? conversationBrain;

  /// True when this caller may summon Ino into a room started without him (host only).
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

/// Result of `POST /ai/calls/ino`: whether the assistant joined and why not.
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

/// One line of a call transcript returned by `GET /ai/calls/{roomId}/transcript`.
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

  /// Stable speaker identity (a brain id, or `assistant`).
  final String? speakerId;
  final String? turnId;

  /// False while the speaker is still talking; the final version of the turn replaces it.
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

/// HTTP client for IntoChat.OS `/ai/calls/*` endpoints.
final class CallApi {
  CallApi({
    required this.baseUri,
    http.Client? client,
    Map<String, String>? headers,
    this._uiClient,
  }) : _client = client ?? http.Client(),
       _headers = headers ?? const {};

  /// Preferred constructor: reuses [IntoChatOSUiClient]'s authenticated `_request` pipeline.
  factory CallApi.fromUiClient(IntoChatOSUiClient uiClient) =>
      CallApi(baseUri: uiClient.baseUri, uiClient: uiClient);

  final Uri baseUri;
  final http.Client _client;
  final Map<String, String> _headers;
  final IntoChatOSUiClient? _uiClient;

  Future<CallLaunchPlan> startCall({
    required String conversationId,
    String? mode,
    bool includeIno = true,
    String? roomId,
    bool videoEnabled = false,
    String? hostBrain,
  }) async {
    if (_uiClient != null) {
      final json = await _uiClient.startCall(
        conversationId: conversationId,
        mode: mode,
        includeIno: includeIno,
        roomId: roomId,
        videoEnabled: videoEnabled,
        hostBrain: hostBrain,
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
        if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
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
    String? hostBrain,
    String? conversationHost,
  }) async {
    if (_uiClient != null) {
      final json = await _uiClient.joinCall(
        roomId: roomId,
        conversationId: conversationId,
        displayName: displayName,
        includeIno: includeIno,
        hostBrain: hostBrain,
        conversationHost: conversationHost,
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
        if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
        if (conversationHost != null && conversationHost.isNotEmpty)
          'conversationHost': conversationHost,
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

  Future<void> leaveCall({
    required String roomId,
    String? hostBrain,
    String? conversationHost,
    String? conversationId,
  }) async {
    if (_uiClient != null) {
      await _uiClient.leaveCall(
        roomId: roomId,
        hostBrain: hostBrain,
        conversationHost: conversationHost,
        conversationId: conversationId,
      );
      return;
    }

    final uri = baseUri.resolve('/ai/calls/leave');
    final resp = await _client.post(
      uri,
      headers: {'Content-Type': 'application/json', ..._headers},
      body: jsonEncode({
        'roomId': roomId,
        if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
        if (conversationHost != null && conversationHost.isNotEmpty)
          'conversationHost': conversationHost,
        if (conversationId != null && conversationId.isNotEmpty)
          'conversationId': conversationId,
      }),
    );

    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw StateError(
        'POST /ai/calls/leave failed: ${resp.statusCode} ${resp.body}',
      );
    }
  }

  /// Reads the durable transcript of [roomId] (late joiner / reconnect history).
  Future<List<CallTranscriptLine>> fetchCallTranscript({
    required String roomId,
    String? hostBrain,
    int take = 500,
  }) async {
    if (_uiClient != null) {
      final lines = await _uiClient.fetchCallTranscript(
        roomId: roomId,
        hostBrain: hostBrain,
        take: take,
      );
      return [for (final line in lines) CallTranscriptLine.fromJson(line)];
    }

    final query = <String, String>{
      'take': '$take',
      if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
    };
    final uri = baseUri
        .resolve('/ai/calls/${Uri.encodeComponent(roomId)}/transcript')
        .replace(queryParameters: query);
    final resp = await _client.get(uri, headers: _headers);
    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw StateError(
        'GET /ai/calls/$roomId/transcript failed: ${resp.statusCode} ${resp.body}',
      );
    }

    final decoded = jsonDecode(resp.body);
    if (decoded is! List) return const [];
    return [
      for (final item in decoded)
        if (item is Map)
          CallTranscriptLine.fromJson(Map<String, dynamic>.from(item)),
    ];
  }

  /// Brings Ino into a room started without him (host only) via `POST /ai/calls/assistant`.
  Future<CallDispatchResult> summonIno({
    required String roomId,
    String? hostBrain,
  }) async {
    if (_uiClient != null) {
      final json = await _uiClient.summonIno(
        roomId: roomId,
        hostBrain: hostBrain,
      );
      return CallDispatchResult.fromJson(json);
    }

    final uri = baseUri.resolve('/ai/calls/assistant');
    final resp = await _client.post(
      uri,
      headers: {'Content-Type': 'application/json', ..._headers},
      body: jsonEncode({
        'roomId': roomId,
        if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
      }),
    );
    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw StateError(
        'POST /ai/calls/ino failed: ${resp.statusCode} ${resp.body}',
      );
    }

    return CallDispatchResult.fromJson(
      jsonDecode(resp.body) as Map<String, dynamic>,
    );
  }

  Future<CallInviteTicket> createInvite({
    required String roomId,
    required String conversationId,
    int ttlMinutes = 120,
    String? hostBrain,
    String? conversationHost,
  }) async {
    if (_uiClient != null) {
      final json = await _uiClient.createInvite(
        roomId: roomId,
        conversationId: conversationId,
        ttlMinutes: ttlMinutes,
        hostBrain: hostBrain,
        conversationHost: conversationHost,
      );
      return CallInviteTicket.fromJson(json);
    }

    final uri = baseUri.resolve(
      '/ai/calls/${Uri.encodeComponent(roomId)}/invite',
    );
    final resp = await _client.post(
      uri,
      headers: {'Content-Type': 'application/json', ..._headers},
      body: jsonEncode({
        'conversationId': conversationId,
        'ttlMinutes': ttlMinutes,
        if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
        if (conversationHost != null && conversationHost.isNotEmpty)
          'conversationHost': conversationHost,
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

  Future<RoomJoinTicket> joinByInvite({
    required String inviteCode,
    String? displayName,
  }) async {
    if (_uiClient != null) {
      final json = await _uiClient.joinByInvite(
        inviteCode: inviteCode,
        displayName: displayName,
      );
      return RoomJoinTicket.fromJson(json);
    }

    final uri = baseUri.resolve('/ai/calls/join-by-invite');
    final resp = await _client.post(
      uri,
      headers: {'Content-Type': 'application/json', ..._headers},
      body: jsonEncode({
        'inviteCode': inviteCode.trim(),
        if (displayName != null && displayName.trim().isNotEmpty)
          'displayName': displayName.trim(),
      }),
    );

    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw StateError(
        'POST /ai/calls/join-by-invite failed: ${resp.statusCode} ${resp.body}',
      );
    }

    return RoomJoinTicket.fromJson(
      jsonDecode(resp.body) as Map<String, dynamic>,
    );
  }
}
