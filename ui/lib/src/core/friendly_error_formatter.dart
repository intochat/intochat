import 'dart:async';
import 'dart:convert';

import 'package:grpc/grpc.dart' show GrpcError, StatusCode;

import 'ui_client.dart';

/// Sanitized, plain-English error payload safe for inline UI display (`DESIGN.md §16`),
/// paired with optional raw diagnostic text for an on-demand scrollable Details sheet.
final class FriendlyError {
  const FriendlyError({
    required this.summary,
    this.technicalDetails,
    this.statusCode,
    this.retryable = true,
  });

  /// Concise, user-readable message (what happened + next step).
  /// Guaranteed free of stack traces, HTTP header dumps, and raw exception class names.
  final String summary;

  /// Optional diagnostic details shown only inside an explicit scrollable modal.
  final String? technicalDetails;

  /// Parsed HTTP status code, if the failure came from an HTTP request.
  final int? statusCode;

  /// Whether offering a Retry button makes sense for this error.
  final bool retryable;
}

/// Converts arbitrary HTTP, RFC 7807 ProblemDetails, socket, and exception errors
/// into concise Warm Ink & Paper user messages without leaking stack traces or
/// overflowing bounded banners.
abstract final class FriendlyErrorFormatter {
  static const int _maxSafeInlineLength = 220;
  static const int _maxStoredDiagnosticsLength = 16000;

  static final RegExp _httpFailurePattern = RegExp(
    r'^(?:[A-Z]+\s+\S+\s+failed:\s*)(\d{3})\s*(.*)$',
    dotAll: true,
  );

  static final RegExp _orleansTimeoutPattern = RegExp(
    r'Response did not arrive on time',
    caseSensitive: false,
  );

  static final RegExp _diagnosticMarkerPattern = RegExp(
    r'(?:^|\n)\s*at\s+[\w.<>+]+\(|--- End of stack trace|HEADERS\s*\r?\n\s*===|System\.[A-Za-z0-9_.]+Exception\b|Microsoft\.[A-Za-z0-9_.]+\b|<!doctype\s+html|<html[\s>]|StackTrace:|Response did not arrive on time|IsAlwaysInterleave|neuron\.host/',
    caseSensitive: false,
  );

  static final RegExp _networkPattern = RegExp(
    r'SocketException|ClientException|Failed host lookup|Connection refused|Connection reset|Connection closed|HandshakeException|Network is unreachable|XMLHttpRequest error|HTTP/2 error|gRPC Error',
    caseSensitive: false,
  );

  /// Formats [error] for an attempted [action] (e.g. `"start the video call"`).
  static FriendlyError format(
    Object error, {
    required String action,
    String? fallbackSummary,
  }) {
    if (error is FriendlyError) return error;

    final cleanAction = action.trim().isEmpty
        ? 'complete that request'
        : action.trim();

    if (error is TimeoutException) {
      return FriendlyError(
        summary: "Couldn't $cleanAction. The request timed out. Try again.",
        technicalDetails: _capDiagnostics(error.toString()),
        retryable: true,
      );
    }

    if (error is GrpcError) {
      return _formatGrpcError(
        error,
        action: cleanAction,
        fallbackSummary: fallbackSummary,
      );
    }

    if (error is UiRequestException) {
      return _formatHttpFailure(
        action: cleanAction,
        statusCode: error.statusCode,
        body: error.body,
        rawDiagnostics: error.toString(),
        explicitDetail: error.detail ?? error.error,
        fallbackSummary: fallbackSummary,
      );
    }

    final raw = error.toString().trim();
    final unwrapped = _stripDartErrorPrefixes(raw);

    if (unwrapped.isEmpty) {
      return FriendlyError(
        summary: fallbackSummary ?? "Couldn't $cleanAction. Try again.",
        retryable: true,
      );
    }

    final httpMatch = _httpFailurePattern.firstMatch(unwrapped);
    if (httpMatch != null) {
      final statusCode = int.tryParse(httpMatch.group(1) ?? '');
      final body = (httpMatch.group(2) ?? '').trim();
      return _formatHttpFailure(
        action: cleanAction,
        statusCode: statusCode,
        body: body,
        rawDiagnostics: raw,
        fallbackSummary: fallbackSummary,
      );
    }

    if (_orleansTimeoutPattern.hasMatch(unwrapped)) {
      return FriendlyError(
        summary: "Couldn't $cleanAction. The request timed out. Try again.",
        technicalDetails: _capDiagnostics(raw),
        retryable: true,
      );
    }

    if (_networkPattern.hasMatch(unwrapped)) {
      return FriendlyError(
        summary: "Couldn't $cleanAction. Check your connection and try again.",
        technicalDetails: _capDiagnostics(raw),
        retryable: true,
      );
    }

    // Check if the error itself is a JSON ProblemDetails payload.
    final problem = _tryParseProblemDetails(unwrapped);
    if (problem != null) {
      return _formatHttpFailure(
        action: cleanAction,
        statusCode: problem.status,
        body: unwrapped,
        rawDiagnostics: raw,
        explicitDetail: problem.detail ?? problem.title,
        fallbackSummary: fallbackSummary,
      );
    }

    // Never expose raw stack traces, headers, or huge multi-line dumps inline.
    if (_looksLikeTechnicalDump(unwrapped)) {
      return FriendlyError(
        summary:
            fallbackSummary ??
            "Couldn't $cleanAction. Something went wrong on the server.",
        technicalDetails: _capDiagnostics(raw),
        retryable: true,
      );
    }

    // Already a concise, safe human-readable message (e.g. "LiveKit offline").
    return FriendlyError(
      summary: _normalizeSingleLine(unwrapped),
      technicalDetails: raw != unwrapped ? _capDiagnostics(raw) : null,
      retryable: true,
    );
  }

  static FriendlyError _formatGrpcError(
    GrpcError error, {
    required String action,
    String? fallbackSummary,
  }) {
    final raw = _capDiagnostics(error.toString());
    final msg = error.message ?? '';

    switch (error.code) {
      case StatusCode.deadlineExceeded:
        return FriendlyError(
          summary: "Couldn't $action. The request timed out. Try again.",
          technicalDetails: raw,
          retryable: true,
        );
      case StatusCode.unavailable:
        return FriendlyError(
          summary:
              "Couldn't $action. The server is unreachable. Check your connection and try again.",
          technicalDetails: raw,
          retryable: true,
        );
      case StatusCode.unauthenticated:
        return FriendlyError(
          summary:
              "Couldn't $action. Your session expired—please sign in again.",
          technicalDetails: raw,
          retryable: false,
        );
      case StatusCode.permissionDenied:
        return FriendlyError(
          summary: "Couldn't $action. You don't have permission for this.",
          technicalDetails: raw,
          retryable: false,
        );
      case StatusCode.unknown when _networkPattern.hasMatch(msg):
        return FriendlyError(
          summary:
              "Couldn't $action. The connection was interrupted. Try again.",
          technicalDetails: raw,
          retryable: true,
        );
      default:
        final safeMessage = _firstSafeHumanMessage([msg]);
        return FriendlyError(
          summary: safeMessage != null
              ? "Couldn't $action. $safeMessage"
              : (fallbackSummary ??
                    "Couldn't $action. Something went wrong on the server."),
          technicalDetails: raw,
          retryable: true,
        );
    }
  }

  static FriendlyError _formatHttpFailure({
    required String action,
    required int? statusCode,
    required String body,
    required String rawDiagnostics,
    String? explicitDetail,
    String? fallbackSummary,
  }) {
    final problem = _tryParseProblemDetails(body);
    final effectiveStatus = statusCode ?? problem?.status;

    final candidate = _firstSafeHumanMessage([
      explicitDetail,
      problem?.detail,
      problem?.title,
      if (!_looksLikeJson(body)) body,
    ]);

    // For 5xx server failures, prefer a clean plain-English summary unless
    // the server sent a structured, verified safe ProblemDetails detail.
    final isServerError = effectiveStatus != null && effectiveStatus >= 500;
    final String summary;
    if (isServerError) {
      final safeStructuredDetail = _firstSafeHumanMessage([
        problem?.detail,
        problem?.title,
      ]);
      if (safeStructuredDetail != null &&
          !_isGenericHttpTitle(safeStructuredDetail)) {
        summary = "Couldn't $action. $safeStructuredDetail";
      } else {
        summary = fallbackSummary ?? _statusSummary(action, effectiveStatus);
      }
    } else if (candidate != null && !_isGenericHttpTitle(candidate)) {
      summary =
          candidate.toLowerCase().startsWith("couldn't") ||
              candidate.toLowerCase().startsWith('unable to')
          ? candidate
          : "Couldn't $action. $candidate";
    } else {
      summary = fallbackSummary ?? _statusSummary(action, effectiveStatus);
    }

    final retryable =
        effectiveStatus == null ||
        effectiveStatus == 408 ||
        effectiveStatus == 429 ||
        effectiveStatus >= 500;

    return FriendlyError(
      summary: _capSummary(summary),
      technicalDetails: _capDiagnostics(rawDiagnostics),
      statusCode: effectiveStatus,
      retryable: retryable,
    );
  }

  static String _statusSummary(
    String action,
    int? statusCode,
  ) => switch (statusCode) {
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

  static String _stripDartErrorPrefixes(String raw) {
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

  static ({String? title, String? detail, int? status})?
  _tryParseProblemDetails(String raw) {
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

  static String? _nonEmptyString(Object? value) {
    if (value is! String) return null;
    final trimmed = value.trim();
    return trimmed.isEmpty ? null : trimmed;
  }

  static String? _firstSafeHumanMessage(List<String?> candidates) {
    for (final raw in candidates) {
      final trimmed = raw?.trim();
      if (trimmed == null || trimmed.isEmpty) continue;
      if (_looksLikeTechnicalDump(trimmed)) continue;
      return _normalizeSingleLine(trimmed);
    }
    return null;
  }

  static bool _looksLikeJson(String value) {
    final t = value.trim();
    return (t.startsWith('{') && t.endsWith('}')) ||
        (t.startsWith('[') && t.endsWith(']'));
  }

  static bool _looksLikeTechnicalDump(String value) {
    if (value.length > _maxSafeInlineLength) return true;
    if (value.contains('\n')) return true;
    if (_diagnosticMarkerPattern.hasMatch(value)) return true;
    if (_networkPattern.hasMatch(value)) return true;
    return false;
  }

  static bool _isGenericHttpTitle(String value) {
    final lower = value.toLowerCase().trim();
    return lower == 'internal server error' ||
        lower == 'bad request' ||
        lower == 'an error occurred while processing your request.' ||
        lower == 'one or more validation errors occurred.';
  }

  static String _normalizeSingleLine(String value) =>
      _capSummary(value.replaceAll(RegExp(r'\s+'), ' ').trim());

  static String _capSummary(String value) {
    if (value.length <= _maxSafeInlineLength) return value;
    return '${value.substring(0, _maxSafeInlineLength - 1).trimRight()}…';
  }

  static String _capDiagnostics(String value) {
    final trimmed = value.trim();
    if (trimmed.length <= _maxStoredDiagnosticsLength) return trimmed;
    return '${trimmed.substring(0, _maxStoredDiagnosticsLength)}\n… (truncated)';
  }
}
