part of 'ui_client.dart';

extension IntoChatOSUiClientVoiceMedia on IntoChatOSUiClient {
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

  Future<Uint8List> fetchAttachmentBytes(String url) async {
    final response = await _request(
      'GET',
      url,
      timeout: const Duration(minutes: 2),
    );
    return Uint8List.fromList(response.bodyBytes);
  }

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
