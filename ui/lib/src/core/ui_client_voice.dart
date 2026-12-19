part of 'ui_client.dart';

extension IntoChatOSUiClientVoice on IntoChatOSUiClient {
  /// Transcribes recorded [audio] bytes (`fileName` names the audio format, e.g. `voice.wav`)
  /// through `POST /ai/transcriptions` and returns the recognized text.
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

  /// Mints a 30-second, single-use opaque ticket via `POST /ai/talk/ticket`
  /// for authenticating browser WebSocket upgrades without query-string bearer tokens.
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

  /// Plans a voice or video call via `POST /ai/calls/start`.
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

  /// Joins a LiveKit peer/group call room via `POST /ai/calls/join`.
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

  /// Brings Ino into a room started without him via `POST /ai/calls/assistant`.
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

  /// Creates a shareable guest invite link via `POST /ai/calls/{roomId}/invite`.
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

  /// Redeems a shareable `/join/{inviteCode}` call invite via `POST /ai/calls/join-by-invite`.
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

  /// Leaves a LiveKit peer/group call room via `POST /ai/calls/leave`.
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

  /// Reads the durable transcript of a call room via `GET /ai/calls/{roomId}/transcript`.
  ///
  /// Used to seed the caption rail for a late joiner or after a reconnect; live lines then
  /// arrive on the `lk.transcription` text stream.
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

  /// Opens a full-duplex voice-mode session over `GET /ai/talk?conversation={id}`.
  ///
  /// On Web, browser WebSockets drop custom `Authorization` / `X-IntoChat-Presence`
  /// headers; when header credentials are present (or [useWebTicket] is true),
  /// this mints a 30-second single-use opaque ticket via `POST /ai/talk/ticket`
  /// (zero query-string bearer tokens). Cookie-only web sessions also authenticate
  /// via the browser's HttpOnly `SameSite` session cookie.
  Future<TalkSocket> talk(
    String conversation, {
    bool useWebTicket = const bool.fromEnvironment('dart.library.js_interop'),
  }) async {
    final headers = <String, String>{
      if (_credentials?.authorizationHeader case final String auth
          when auth.isNotEmpty)
        'authorization': auth,
      if (_presenceToken case final String token when token.isNotEmpty)
        'x-intochat-presence': token,
      if (_http.cookies.isNotEmpty)
        'cookie': _http.cookies.entries
            .map((entry) => '${entry.key}=${entry.value}')
            .join('; '),
    };

    String? ticket;
    if (useWebTicket) {
      ticket = await mintTalkTicket(conversation);
    }

    final unixSocketPath = baseUri.scheme == 'unix'
        ? Uri.decodeComponent(baseUri.path)
        : null;
    final uri = _talkUri(baseUri, conversation, ticket: ticket);
    return TalkSocket.connect(
      uri,
      headers: useWebTicket ? const {} : headers,
      unixSocketPath: unixSocketPath,
    );
  }

  /// Uploads a validated attachment or voice-note clip via `POST /ai/attachments`.
  ///
  /// Files larger than [kChunkedUploadThresholdBytes] are sent in 8 MiB chunks
  /// (`/ai/attachments/chunked/...`) so they pass proxies that cap a single
  /// request at 100 MB and never hit one long request timeout.
  Future<AttachmentNode> uploadAttachment(
    Uint8List bytes,
    String fileName, {
    required String mediaType,
    bool isVoiceNote = false,
    int? durationMs,
    String? conversation,
    bool transcribe = true,
  }) async {
    if (!isVoiceNote && bytes.length > kChunkedUploadThresholdBytes) {
      return _uploadAttachmentChunked(
        bytes,
        fileName,
        mediaType: mediaType,
        conversation: conversation,
      );
    }
    final query = <String, String>{
      'fileName': fileName.trim(),
      if (isVoiceNote) 'kind': 'voice-note',
      if (durationMs != null) 'durationMs': '$durationMs',
      if (conversation != null && conversation.trim().isNotEmpty)
        'conversation': conversation.trim(),
      if (isVoiceNote && !transcribe) 'transcribe': 'false',
    };
    final path = Uri(
      path: '/ai/attachments',
      queryParameters: query,
    ).toString();
    final response = await _request(
      'POST',
      path,
      bodyBytes: bytes,
      contentType: mediaType,
      timeout: const Duration(minutes: 3),
    );
    final decoded = jsonDecode(response.body);
    if (decoded is Map) {
      return AttachmentNode.fromJson(Map<String, dynamic>.from(decoded));
    }
    throw StateError('Attachment upload response was not a JSON object.');
  }

  Future<AttachmentNode> _uploadAttachmentChunked(
    Uint8List bytes,
    String fileName, {
    required String mediaType,
    String? conversation,
  }) async {
    final init = await _request(
      'POST',
      '/ai/attachments/chunked/init',
      body: <String, dynamic>{
        'fileName': fileName.trim(),
        'mediaType': mediaType,
        'totalBytes': bytes.length,
        if (conversation != null && conversation.trim().isNotEmpty)
          'conversation': conversation.trim(),
      },
      timeout: const Duration(seconds: 30),
    );
    final initJson = jsonDecode(init.body) as Map<String, dynamic>;
    final uploadId = initJson['uploadId'] as String;
    final chunkSize =
        (initJson['chunkSizeBytes'] as num?)?.toInt() ??
        kChunkedUploadThresholdBytes;

    for (var offset = 0; offset < bytes.length; offset += chunkSize) {
      final end = offset + chunkSize > bytes.length
          ? bytes.length
          : offset + chunkSize;
      final chunk = Uint8List.sublistView(bytes, offset, end);
      for (var attempt = 1; ; attempt++) {
        try {
          await _request(
            'PUT',
            '/ai/attachments/chunked/$uploadId?offset=$offset',
            bodyBytes: chunk,
            contentType: 'application/octet-stream',
            timeout: const Duration(seconds: 90),
          );
          break;
        } catch (_) {
          if (attempt >= 3) rethrow;
        }
      }
    }

    final done = await _request(
      'POST',
      '/ai/attachments/chunked/$uploadId/complete',
      timeout: const Duration(minutes: 2),
    );
    final decoded = jsonDecode(done.body);
    if (decoded is Map) {
      return AttachmentNode.fromJson(Map<String, dynamic>.from(decoded));
    }
    throw StateError('Attachment upload response was not a JSON object.');
  }

  /// Downloads brain-owned attachment bytes via an authenticated `GET /ai/attachments/{id}`.
  Future<Uint8List> fetchAttachmentBytes(String url) async {
    final response = await _request(
      'GET',
      url,
      timeout: const Duration(minutes: 2),
    );
    return Uint8List.fromList(response.bodyBytes);
  }

  /// Synthesizes [text] into playable audio bytes (WAV) through `POST /ai/speech`.
  Future<Uint8List> speak(String text) async {
    final trimmed = text.trim();
    if (trimmed.isEmpty) {
      throw ArgumentError.value(text, 'text', 'Speech text must not be empty.');
    }
    final response = await _request(
      'POST',
      '/ai/speech',
      body: {'text': trimmed},
      timeout: const Duration(minutes: 2),
    );
    return Uint8List.fromList(response.bodyBytes);
  }
}

/// Attachments above this size use the chunked upload protocol.
const int kChunkedUploadThresholdBytes = 8 * 1024 * 1024;

Uri _talkUri(Uri baseUri, String conversation, {String? ticket}) {
  final trimmed = conversation.trim();
  if (trimmed.isEmpty) {
    throw ArgumentError.value(
      conversation,
      'conversation',
      'Conversation id must not be empty.',
    );
  }
  final query = <String, String>{
    'conversation': trimmed,
    if (ticket != null && ticket.trim().isNotEmpty) 'ticket': ticket.trim(),
  };
  final effectiveBase = baseUri.scheme == 'unix'
      ? Uri.parse('http://localhost')
      : baseUri;
  final httpUri = effectiveBase.resolve(
    Uri(path: '/ai/talk', queryParameters: query).toString(),
  );
  return httpUri.replace(scheme: httpUri.scheme == 'https' ? 'wss' : 'ws');
}

String _audioContentType(String fileName) {
  final lower = fileName.toLowerCase();
  if (lower.endsWith('.wav')) return 'audio/wav';
  if (lower.endsWith('.ogg')) return 'audio/ogg';
  if (lower.endsWith('.opus')) return 'audio/opus';
  if (lower.endsWith('.mp3')) return 'audio/mpeg';
  if (lower.endsWith('.m4a') || lower.endsWith('.mp4')) return 'audio/mp4';
  if (lower.endsWith('.webm')) return 'audio/webm';
  if (lower.endsWith('.flac')) return 'audio/flac';
  return 'application/octet-stream';
}
