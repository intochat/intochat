import 'dart:convert';

const int maxSafeInlineLength = 220;
const int maxDebugDiagnosticsLength = 4000;
const int maxReleaseDiagnosticsLength = 512;

final RegExp diagnosticMarkerPattern = RegExp(
  r'(?:^|\n)\s*at\s+[\w.<>+]+\(|--- End of stack trace|HEADERS\s*\r?\n\s*===|System\.[A-Za-z0-9_.]+Exception\b|Microsoft\.[A-Za-z0-9_.]+\b|<!doctype\s+html|<html[\s>]|StackTrace:|Response did not arrive on time|IsAlwaysInterleave|neuron\.host/|HTTP\s+\d{3}\b',
  caseSensitive: false,
);

final RegExp networkErrorPattern = RegExp(
  r'SocketException|ClientException|Failed host lookup|Connection refused|Connection reset|Connection closed|HandshakeException|Network is unreachable|XMLHttpRequest error|HTTP/2 error|gRPC Error|WebSocketChannelException',
  caseSensitive: false,
);

/// Deterministic pre-commit HTTP rejections where no state mutation occurred.
bool isPreCommitRejectionStatus(int? statusCode) =>
    statusCode == 400 ||
    statusCode == 401 ||
    statusCode == 403 ||
    statusCode == 404;

String statusSummary(String action, int? statusCode, {bool? nothingChanged}) {
  if (statusCode == 408) {
    return "Couldn't $action. The request timed out. Check whether it completed before trying again.";
  }
  final assertUnchanged =
      nothingChanged ?? isPreCommitRejectionStatus(statusCode);
  final unchanged = assertUnchanged ? ' Nothing changed.' : '';
  return switch (statusCode) {
    400 => "Couldn't $action.$unchanged Check your input and try again.",
    401 => "Couldn't $action.$unchanged Sign in again and try once more.",
    403 =>
      "Couldn't $action.$unchanged You don't have permission for this right now.",
    404 =>
      "Couldn't $action.$unchanged This item or service isn't available right now.",
    429 =>
      "Couldn't $action.$unchanged Too many requests right now. Wait a moment and try again.",
    503 =>
      "Couldn't $action.$unchanged The service is temporarily unavailable. Try again in a moment.",
    final code? when code >= 500 =>
      "Couldn't $action.$unchanged The server ran into an error. Try again.",
    _ => "Couldn't $action.$unchanged Try again.",
  };
}

String stripDartErrorPrefixes(String raw) {
  var current = raw.trim();
  const prefixes = [
    'Unable to start call:',
    'Invite failed:',
    'Bad state:',
    'Exception:',
    'Invalid argument(s):',
    'FormatException:',
    'StateError:',
  ];
  var changed = true;
  while (changed) {
    changed = false;
    for (final prefix in prefixes) {
      if (current.startsWith(prefix)) {
        current = current.substring(prefix.length).trim();
        changed = true;
      }
    }
  }
  return current;
}

({String? title, String? detail, int? status, String? traceId})?
tryParseProblemDetails(String raw) {
  final trimmed = raw.trim();
  if (!trimmed.startsWith('{') || !trimmed.endsWith('}')) return null;
  try {
    final decoded = jsonDecode(trimmed);
    if (decoded is! Map) return null;
    final title = nonEmptyString(decoded['title']);
    final detail =
        nonEmptyString(decoded['detail']) ??
        nonEmptyString(decoded['error']) ??
        nonEmptyString(decoded['message']);
    final traceId =
        nonEmptyString(decoded['traceId']) ??
        nonEmptyString(decoded['correlationId']) ??
        nonEmptyString(decoded['requestId']);
    final rawStatus = decoded['status'];
    final status = rawStatus is int
        ? rawStatus
        : (rawStatus is num ? rawStatus.toInt() : null);
    if (title == null && detail == null && status == null && traceId == null) {
      return null;
    }
    return (title: title, detail: detail, status: status, traceId: traceId);
  } catch (_) {
    return null;
  }
}

String? nonEmptyString(Object? value) {
  if (value is! String) return null;
  final trimmed = value.trim();
  return trimmed.isEmpty ? null : trimmed;
}

String? firstSafeHumanMessage(List<String?> candidates) {
  for (final raw in candidates) {
    final trimmed = raw?.trim();
    if (trimmed == null || trimmed.isEmpty) continue;
    if (looksLikeTechnicalDump(trimmed)) continue;
    return normalizeSingleLine(trimmed);
  }
  return null;
}

String capitalizeSentence(String value) {
  final trimmed = value.trim();
  if (trimmed.isEmpty) return trimmed;
  final first = trimmed[0];
  final capitalized = first.toUpperCase() + trimmed.substring(1);
  final last = capitalized[capitalized.length - 1];
  if (last == '.' || last == '!' || last == '?') return capitalized;
  return '$capitalized.';
}

bool looksLikeJson(String value) {
  final t = value.trim();
  return (t.startsWith('{') && t.endsWith('}')) ||
      (t.startsWith('[') && t.endsWith(']'));
}

bool looksLikeTechnicalDump(String value) {
  if (value.length > maxSafeInlineLength) return true;
  if (value.contains('\n')) return true;
  if (diagnosticMarkerPattern.hasMatch(value)) return true;
  if (networkErrorPattern.hasMatch(value)) return true;
  return false;
}

bool isGenericHttpTitle(String value) {
  final lower = value.toLowerCase().trim();
  return lower == 'internal server error' ||
      lower == 'bad request' ||
      lower == 'an error occurred while processing your request.' ||
      lower == 'one or more validation errors occurred.';
}

String normalizeSingleLine(String value) => capSummary(
  value.replaceAll('\u2014', '. ').replaceAll(RegExp(r'\s+'), ' ').trim(),
);

String capSummary(String value) {
  if (value.length <= maxSafeInlineLength) return value;
  return '${value.substring(0, maxSafeInlineLength - 1).trimRight()}…';
}

String? formatDiagnostics(
  String value, {
  required bool redactForProduction,
  int? statusCode,
  String? traceId,
}) {
  final trimmed = value.trim();
  if (redactForProduction) {
    final parts = <String>[];
    if (statusCode != null) parts.add('HTTP $statusCode');
    if (traceId != null && traceId.isNotEmpty) {
      parts.add('Reference: $traceId');
    }
    if (!diagnosticMarkerPattern.hasMatch(trimmed) &&
        !trimmed.contains('\n') &&
        trimmed.isNotEmpty) {
      parts.add(trimmed);
    }
    if (parts.isEmpty) {
      return 'Internal diagnostics redacted in release build.';
    }
    final joined = parts.join('\n');
    if (joined.length <= maxReleaseDiagnosticsLength) return joined;
    return '${joined.substring(0, maxReleaseDiagnosticsLength)}…';
  }

  final buffer = StringBuffer();
  if (traceId != null && traceId.isNotEmpty && !trimmed.contains(traceId)) {
    buffer.writeln('Reference: $traceId');
  }
  buffer.write(trimmed);
  final combined = buffer.toString().trim();
  if (combined.isEmpty) return null;
  if (combined.length <= maxDebugDiagnosticsLength) return combined;
  return '${combined.substring(0, maxDebugDiagnosticsLength)}\n… (truncated)';
}
