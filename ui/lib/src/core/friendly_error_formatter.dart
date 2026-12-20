import 'dart:async';
import 'dart:convert';

import 'package:grpc/grpc.dart' show GrpcError, StatusCode;

import 'ui_client.dart';
part 'friendly_error_formatter_helpers.dart';


final class FriendlyError {
  const FriendlyError({
    required this.summary,
    this.technicalDetails,
    this.statusCode,
    this.retryable = true,
  });

  final String summary;

  final String? technicalDetails;

  final int? statusCode;

  final bool retryable;
}

abstract final class FriendlyErrorFormatter {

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

    if (_looksLikeTechnicalDump(unwrapped)) {
      return FriendlyError(
        summary:
            fallbackSummary ??
            "Couldn't $cleanAction. Something went wrong on the server.",
        technicalDetails: _capDiagnostics(raw),
        retryable: true,
      );
    }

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

}
