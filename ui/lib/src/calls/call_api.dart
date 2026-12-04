import 'dart:convert';

import 'package:http/http.dart' as http;

import 'direct_webrtc_voice_controller.dart';

/// HTTP client for IntoChat.OS `/ai/calls/*` endpoints.
final class CallApi {
  CallApi({required this.baseUri, http.Client? client, Map<String, String>? headers})
      : _client = client ?? http.Client(),
        _headers = headers ?? const {};

  final Uri baseUri;
  final http.Client _client;
  final Map<String, String> _headers;

  Future<RealtimeWebRtcTicket> mintRealtimeSession({String? voice, String? instructions}) async {
    final uri = baseUri.resolve('/ai/calls/realtime-session');
    final resp = await _client.post(
      uri,
      headers: {'Content-Type': 'application/json', ..._headers},
      body: jsonEncode({
        if (voice != null && voice.isNotEmpty) 'voice': voice,
        if (instructions != null && instructions.isNotEmpty) 'instructions': instructions,
      }),
    );

    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw StateError('POST /ai/calls/realtime-session failed: ${resp.statusCode} ${resp.body}');
    }

    return RealtimeWebRtcTicket.fromJson(jsonDecode(resp.body) as Map<String, dynamic>);
  }
}
