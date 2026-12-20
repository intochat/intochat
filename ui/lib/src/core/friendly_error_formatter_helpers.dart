part of 'friendly_error_formatter.dart';

const int _maxSafeInlineLength = 220;
const int _maxStoredDiagnosticsLength = 16000;

String _statusSummary(String action, int? statusCode) => switch (statusCode) {
  401 => "Couldn't $action. Sign in again and try once more.",
  403 => "Couldn't $action. You don't have permission for this right now.",
  404 => "Couldn't $action. This service isn't available right now.",
  408 => "Couldn't $action. The request timed out. Try again.",
  429 => "Couldn't $action. Too many requests — wait a moment and try again.",
  503 => "Couldn't $action. The service is temporarily unavailable.",
  final code? when code >= 500 =>
    "Couldn't $action. The server ran into an error.",
  _ => "Couldn't $action. Try again.",
};

String _stripDartErrorPrefixes(String raw) {
  var current = raw.trim();
  const prefixes = [
    'Unable to start call:',
    'Invite failed:',
    'Bad state:',
    'Exception:',
    'Invalid argument(s):',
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

({String? title, String? detail, int? status})? _tryParseProblemDetails(
  String raw,
) {
  final trimmed = raw.trim();
  if (!trimmed.startsWith('{') || !trimmed.endsWith('}')) return null;
  try {
    final decoded = jsonDecode(trimmed);
    if (decoded is! Map) return null;
    final title = _nonEmptyString(decoded['title']);
    final detail =
        _nonEmptyString(decoded['detail']) ??
        _nonEmptyString(decoded['error']) ??
        _nonEmptyString(decoded['message']);
    final rawStatus = decoded['status'];
    final status = rawStatus is int
        ? rawStatus
        : (rawStatus is num ? rawStatus.toInt() : null);
    if (title == null && detail == null && status == null) return null;
    return (title: title, detail: detail, status: status);
  } catch (_) {
    return null;
  }
}

String? _nonEmptyString(Object? value) {
  if (value is! String) return null;
  final trimmed = value.trim();
  return trimmed.isEmpty ? null : trimmed;
}

String? _firstSafeHumanMessage(List<String?> candidates) {
  for (final raw in candidates) {
    final trimmed = raw?.trim();
    if (trimmed == null || trimmed.isEmpty) continue;
    if (_looksLikeTechnicalDump(trimmed)) continue;
    return _normalizeSingleLine(trimmed);
  }
  return null;
}

bool _looksLikeJson(String value) {
  final t = value.trim();
  return (t.startsWith('{') && t.endsWith('}')) ||
      (t.startsWith('[') && t.endsWith(']'));
}

bool _looksLikeTechnicalDump(String value) {
  if (value.length > _maxSafeInlineLength) return true;
  if (value.contains('\n')) return true;
  if (FriendlyErrorFormatter._diagnosticMarkerPattern.hasMatch(value)) {
    return true;
  }
  if (FriendlyErrorFormatter._networkPattern.hasMatch(value)) return true;
  return false;
}

bool _isGenericHttpTitle(String value) {
  final lower = value.toLowerCase().trim();
  return lower == 'internal server error' ||
      lower == 'bad request' ||
      lower == 'an error occurred while processing your request.' ||
      lower == 'one or more validation errors occurred.';
}

String _normalizeSingleLine(String value) =>
    _capSummary(value.replaceAll(RegExp(r'\s+'), ' ').trim());

String _capSummary(String value) {
  if (value.length <= _maxSafeInlineLength) return value;
  return '${value.substring(0, _maxSafeInlineLength - 1).trimRight()}…';
}

String _capDiagnostics(String value) {
  final trimmed = value.trim();
  if (trimmed.length <= _maxStoredDiagnosticsLength) return trimmed;
  return '${trimmed.substring(0, _maxStoredDiagnosticsLength)}\n… (truncated)';
}
