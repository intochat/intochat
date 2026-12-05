import 'dart:async';
import 'dart:convert';
import 'dart:io';

/// Standard AG-UI event types emitted by `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore`
/// at `DevUIHosting.AguiPath` (`/agui/ino`).
enum AguiEventType {
  runStarted('RUN_STARTED'),
  runFinished('RUN_FINISHED'),
  runError('RUN_ERROR'),
  textMessageStart('TEXT_MESSAGE_START'),
  textMessageContent('TEXT_MESSAGE_CONTENT'),
  textMessageEnd('TEXT_MESSAGE_END'),
  toolCallStart('TOOL_CALL_START'),
  toolCallArgs('TOOL_CALL_ARGS'),
  toolCallEnd('TOOL_CALL_END'),
  stateSnapshot('STATE_SNAPSHOT'),
  stateDelta('STATE_DELTA'),
  unknown('UNKNOWN');

  const AguiEventType(this.wire);
  final String wire;

  static AguiEventType parse(String? raw) => values.firstWhere(
    (e) => e.wire == raw,
    orElse: () => AguiEventType.unknown,
  );
}

/// A single decoded AG-UI SSE event payload.
final class AguiEvent {
  const AguiEvent({required this.type, required this.raw});

  final AguiEventType type;
  final Map<String, dynamic> raw;

  String? get delta => raw['delta'] as String?;
  String? get messageId => raw['messageId'] as String?;
  String? get toolCallId => raw['toolCallId'] as String?;
  String? get toolCallName => raw['toolCallName'] as String?;
  String? get errorMessage => raw['message'] as String?;
  Map<String, dynamic>? get snapshot =>
      raw['snapshot'] as Map<String, dynamic>?;

  factory AguiEvent.fromJson(Map<String, dynamic> json) => AguiEvent(
    type: AguiEventType.parse(json['type'] as String?),
    raw: json,
  );
}

/// Parses an AG-UI Server-Sent Events (SSE) byte/line stream into [AguiEvent]s.
Stream<AguiEvent> parseAguiSseLines(Stream<String> lines) async* {
  final buffer = StringBuffer();
  await for (final line in lines) {
    if (line.isEmpty) {
      if (buffer.isNotEmpty) {
        final payload = buffer.toString().trim();
        buffer.clear();
        if (payload.isNotEmpty && payload != '[DONE]') {
          final decoded = jsonDecode(payload);
          if (decoded is Map<String, dynamic>) {
            yield AguiEvent.fromJson(decoded);
          }
        }
      }
      continue;
    }
    if (line.startsWith('data:')) {
      buffer.writeln(line.substring(5).trimLeft());
    }
  }
  if (buffer.isNotEmpty) {
    final payload = buffer.toString().trim();
    if (payload.isNotEmpty && payload != '[DONE]') {
      final decoded = jsonDecode(payload);
      if (decoded is Map<String, dynamic>) {
        yield AguiEvent.fromJson(decoded);
      }
    }
  }
}

/// Minimal AG-UI client for IntoChat.OS.Kernel's `/agui/ino` endpoint.
final class AguiClient {
  AguiClient({
    required this.baseUri,
    this.path = '/agui/ino',
    Map<String, String>? defaultHeaders,
    HttpClient? httpClient,
  }) : _defaultHeaders = defaultHeaders ?? const {},
       _http = httpClient ?? HttpClient();

  final Uri baseUri;
  final String path;
  final Map<String, String> _defaultHeaders;
  final HttpClient _http;

  /// Sends a user message to `/agui/ino` and streams decoded [AguiEvent]s.
  Stream<AguiEvent> run({
    required String threadId,
    required String runId,
    required String content,
    Map<String, String>? headers,
  }) async* {
    final uri = baseUri.resolve(path);
    final req = await _http.postUrl(uri);
    req.headers.contentType = ContentType.json;
    req.headers.set(HttpHeaders.acceptHeader, 'text/event-stream');
    _defaultHeaders.forEach(req.headers.set);
    headers?.forEach(req.headers.set);

    req.write(
      jsonEncode({
        'threadId': threadId,
        'runId': runId,
        'messages': [
          {'id': '$runId-user', 'role': 'user', 'content': content},
        ],
      }),
    );

    final res = await req.close();
    if (res.statusCode < 200 || res.statusCode >= 300) {
      final body = await res.transform(utf8.decoder).join();
      throw HttpException(
        'AG-UI request failed (${res.statusCode}): $body',
        uri: uri,
      );
    }

    yield* parseAguiSseLines(
      res.transform(utf8.decoder).transform(const LineSplitter()),
    );
  }

  void close() => _http.close(force: true);
}
