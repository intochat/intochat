import 'dart:async';
import 'dart:convert';

import 'package:http/http.dart' as http;

/// Standard AG-UI event types emitted by `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore`
/// at `DevUIHosting.AguiPath` (`/agui/ino`).
enum AguiEventType {
  runStarted('RUN_STARTED'),
  runFinished('RUN_FINISHED'),
  runError('RUN_ERROR'),
  stepStarted('STEP_STARTED'),
  stepFinished('STEP_FINISHED'),
  thinkingStart('THINKING_START'),
  thinkingTextMessageContent('THINKING_TEXT_MESSAGE_CONTENT'),
  thinkingEnd('THINKING_END'),
  textMessageStart('TEXT_MESSAGE_START'),
  textMessageContent('TEXT_MESSAGE_CONTENT'),
  textMessageEnd('TEXT_MESSAGE_END'),
  toolCallStart('TOOL_CALL_START'),
  toolCallArgs('TOOL_CALL_ARGS'),
  toolCallEnd('TOOL_CALL_END'),
  toolCallResult('TOOL_CALL_RESULT'),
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
  String? get content => raw['content'] as String?;
  String? get messageId => raw['messageId'] as String?;
  String? get toolCallId => raw['toolCallId'] as String?;
  String? get toolCallName => raw['toolCallName'] as String?;
  String? get stepName => raw['stepName'] as String?;
  String? get errorMessage => raw['message'] as String?;
  Map<String, dynamic>? get snapshot =>
      raw['snapshot'] as Map<String, dynamic>?;

  factory AguiEvent.fromJson(Map<String, dynamic> json) =>
      AguiEvent(type: AguiEventType.parse(json['type'] as String?), raw: json);
}

/// Parses an AG-UI Server-Sent Events (SSE) line stream into [AguiEvent]s.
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

/// Abstract runner contract so [ThreadRunController] can be tested without HTTP.
abstract interface class AguiRunner {
  Stream<AguiEvent> run({
    required String threadId,
    required String runId,
    required String content,
    Map<String, String>? headers,
  });
}

/// Authenticated AG-UI SSE client for IntoChat.OS.Kernel's `/agui/ino` endpoint.
///
/// Uses `package:http` so it shares [IntoChatOSUiClient.httpClient] (session
/// cookies, credentials, presence headers) and works on both desktop and web.
final class AguiClient implements AguiRunner {
  AguiClient({
    required this.baseUri,
    this.path = '/agui/ino',
    Map<String, String>? defaultHeaders,
    http.Client? httpClient,
  }) : _defaultHeaders = defaultHeaders ?? const {},
       _http = httpClient ?? http.Client(),
       _ownsClient = httpClient == null;

  final Uri baseUri;
  final String path;
  final Map<String, String> _defaultHeaders;
  final http.Client _http;
  final bool _ownsClient;

  @override
  Stream<AguiEvent> run({
    required String threadId,
    required String runId,
    required String content,
    Map<String, String>? headers,
  }) async* {
    final uri = baseUri.resolve(path);
    final req = http.Request('POST', uri)
      ..headers['content-type'] = 'application/json'
      ..headers['accept'] = 'text/event-stream'
      ..headers.addAll(_defaultHeaders);
    if (headers != null) {
      req.headers.addAll(headers);
    }
    req.body = jsonEncode({
      'threadId': threadId,
      'runId': runId,
      'messages': [
        {'id': '$runId-user', 'role': 'user', 'content': content},
      ],
    });

    final res = await _http.send(req);
    if (res.statusCode < 200 || res.statusCode >= 300) {
      final body = await res.stream.bytesToString();
      throw http.ClientException(
        'AG-UI request failed (${res.statusCode}): $body',
        uri,
      );
    }

    yield* parseAguiSseLines(
      res.stream.transform(utf8.decoder).transform(const LineSplitter()),
    );
  }

  void close() {
    if (_ownsClient) {
      _http.close();
    }
  }
}
