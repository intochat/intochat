import 'dart:convert';

import 'package:http/http.dart' as http;

import '../core/ui_client.dart';

part 'call_api_models.dart';

final class CallApi {
  CallApi({
    required this.baseUri,
    http.Client? client,
    Map<String, String>? headers,
    this._uiClient,
  }) : _client = client ?? http.Client(),
       _headers = headers ?? const {};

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
