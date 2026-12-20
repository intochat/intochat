part of 'ui_client.dart';

extension IntoChatOSUiClientVoice on IntoChatOSUiClient {
  Future<String> transcribe(Uint8List audio, String fileName) async {
    final trimmed = fileName.trim();
    final safeName = trimmed.isEmpty ? 'voice.wav' : trimmed;
    final path = Uri(
      path: '/ai/transcriptions',
      queryParameters: {'fileName': safeName},
    ).toString();
    final response = await _request(
      'POST',
      path,
      bodyBytes: audio,
      contentType: _audioContentType(safeName),
      timeout: const Duration(minutes: 5),
    );
    final decoded = response.body.isEmpty
        ? const <String, dynamic>{}
        : jsonDecode(response.body);
    if (decoded is Map && decoded['text'] is String) {
      return decoded['text'] as String;
    }
    throw StateError('Transcription response missing text.');
  }

  Future<String> mintTalkTicket(String conversation) async {
    final trimmed = conversation.trim();
    if (trimmed.isEmpty) {
      throw ArgumentError.value(
        conversation,
        'conversation',
        'Conversation id must not be empty.',
      );
    }
    final response = await _request(
      'POST',
      '/ai/talk/ticket',
      body: {'conversation': trimmed},
      timeout: const Duration(seconds: 15),
    );
    final decoded = response.body.isEmpty
        ? const <String, dynamic>{}
        : jsonDecode(response.body);
    if (decoded is Map &&
        decoded['ticket'] is String &&
        (decoded['ticket'] as String).isNotEmpty) {
      return decoded['ticket'] as String;
    }
    throw StateError('Talk ticket response missing ticket.');
  }

  Future<Map<String, dynamic>> startCall({
    required String conversationId,
    String? mode,
    bool includeIno = true,
    String? roomId,
    bool videoEnabled = false,
    String? hostBrain,
  }) async {
    final response = await _request(
      'POST',
      '/ai/calls/start',
      body: <String, dynamic>{
        'conversationId': conversationId,
        if (mode != null && mode.isNotEmpty) 'mode': mode,
        'includeIno': includeIno,
        if (roomId != null && roomId.isNotEmpty) 'roomId': roomId,
        'videoEnabled': videoEnabled,
        if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
      },
      timeout: const Duration(seconds: 20),
    );
    final decoded = response.body.isEmpty
        ? const <String, dynamic>{}
        : jsonDecode(response.body);
    if (decoded is Map<String, dynamic>) {
      return decoded;
    }
    throw StateError('Start call response was not a JSON object.');
  }

  Future<Map<String, dynamic>> joinCall({
    required String roomId,
    required String conversationId,
    String? displayName,
    bool? includeIno,
    String? hostBrain,
    String? conversationHost,
  }) async {
    final response = await _request(
      'POST',
      '/ai/calls/join',
      body: <String, dynamic>{
        'roomId': roomId,
        'conversationId': conversationId,
        if (displayName != null && displayName.isNotEmpty)
          'displayName': displayName,
        'includeIno': ?includeIno,
        if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
        if (conversationHost != null && conversationHost.isNotEmpty)
          'conversationHost': conversationHost,
      },
      timeout: const Duration(seconds: 20),
    );
    final decoded = response.body.isEmpty
        ? const <String, dynamic>{}
        : jsonDecode(response.body);
    if (decoded is Map<String, dynamic>) {
      return decoded;
    }
    throw StateError('Join call response was not a JSON object.');
  }

  Future<Map<String, dynamic>> summonIno({
    required String roomId,
    String? hostBrain,
  }) async {
    final response = await _request(
      'POST',
      '/ai/calls/assistant',
      body: <String, dynamic>{
        'roomId': roomId,
        if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
      },
      timeout: const Duration(seconds: 30),
    );
    final decoded = response.body.isEmpty
        ? const <String, dynamic>{}
        : jsonDecode(response.body);
    if (decoded is Map<String, dynamic>) {
      return decoded;
    }
    throw StateError('Summon Ino response was not a JSON object.');
  }

  Future<Map<String, dynamic>> createInvite({
    required String roomId,
    required String conversationId,
    int ttlMinutes = 120,
    String? hostBrain,
    String? conversationHost,
  }) async {
    final response = await _request(
      'POST',
      '/ai/calls/${Uri.encodeComponent(roomId)}/invite',
      body: <String, dynamic>{
        'conversationId': conversationId,
        'ttlMinutes': ttlMinutes,
        if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
        if (conversationHost != null && conversationHost.isNotEmpty)
          'conversationHost': conversationHost,
      },
      timeout: const Duration(seconds: 20),
    );
    final decoded = response.body.isEmpty
        ? const <String, dynamic>{}
        : jsonDecode(response.body);
    if (decoded is Map<String, dynamic>) {
      return decoded;
    }
    throw StateError('Create invite response was not a JSON object.');
  }

  Future<Map<String, dynamic>> joinByInvite({
    required String inviteCode,
    String? displayName,
  }) async {
    final response = await _request(
      'POST',
      '/ai/calls/join-by-invite',
      body: <String, dynamic>{
        'inviteCode': inviteCode.trim(),
        if (displayName != null && displayName.trim().isNotEmpty)
          'displayName': displayName.trim(),
      },
      timeout: const Duration(seconds: 20),
    );
    final decoded = response.body.isEmpty
        ? const <String, dynamic>{}
        : jsonDecode(response.body);
    if (decoded is Map<String, dynamic>) {
      return decoded;
    }
    throw StateError('Join-by-invite response was not a JSON object.');
  }

  Future<void> leaveCall({
    required String roomId,
    String? hostBrain,
    String? conversationHost,
    String? conversationId,
  }) async {
    await _request(
      'POST',
      '/ai/calls/leave',
      body: <String, dynamic>{
        'roomId': roomId,
        if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
        if (conversationHost != null && conversationHost.isNotEmpty)
          'conversationHost': conversationHost,
        if (conversationId != null && conversationId.isNotEmpty)
          'conversationId': conversationId,
      },
      timeout: const Duration(seconds: 15),
    );
  }

  Future<List<Map<String, dynamic>>> fetchCallTranscript({
    required String roomId,
    String? hostBrain,
    int take = 500,
  }) async {
    final query = <String, String>{
      'take': '$take',
      if (hostBrain != null && hostBrain.isNotEmpty) 'hostBrain': hostBrain,
    };
    final path =
        '/ai/calls/${Uri.encodeComponent(roomId)}/transcript?${Uri(queryParameters: query).query}';
    final response = await _request(
      'GET',
      path,
      timeout: const Duration(seconds: 15),
    );
    final decoded = jsonDecode(response.body);
    if (decoded is! List) return const [];
    return [
      for (final item in decoded)
        if (item is Map) Map<String, dynamic>.from(item),
    ];
  }

}
