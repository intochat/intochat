import 'dart:async';

import 'package:flutter/foundation.dart' show immutable;
import 'package:grpc/grpc.dart' show GrpcError, StatusCode;

import 'package:intochat_os_flutter_shell/controls/feedback/friendly_error_formatter_helpers.dart';

@immutable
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

  static final RegExp _kernelHttpPattern = RegExp(
    r'(?:returned|failed with)\s+HTTP\s+(\d{3})(?::\s*(.*))?$',
    caseSensitive: false,
    dotAll: true,
  );

  static final RegExp _orleansTimeoutPattern = RegExp(
    r'Response did not arrive on time',
    caseSensitive: false,
  );

  static final RegExp _noViewPublishedPattern = RegExp(
    r'^No (?:child )?view published for\b',
    caseSensitive: false,
  );

  static FriendlyError format(
    Object error, {
    required String action,
    String? fallbackSummary,
    bool nothingChanged = true,
  }) {
    if (error is FriendlyError) return error;

    final cleanAction = action.trim().isEmpty
        ? 'complete that request'
        : action.trim();
    final unchanged = nothingChanged ? ' Nothing changed.' : '';

    if (error is TimeoutException) {
      return FriendlyError(
        summary:
            "Couldn't $cleanAction.$unchanged The request timed out. Try again.",
        technicalDetails: capDiagnostics(error.toString()),
        retryable: true,
      );
    }

    if (error is GrpcError) {
      return _formatGrpcError(
        error,
        action: cleanAction,
        nothingChanged: nothingChanged,
      );
    }

    final raw = error.toString().trim();
    final unwrapped = stripDartErrorPrefixes(raw);

    if (unwrapped.isEmpty) {
      return FriendlyError(
        summary:
            fallbackSummary ?? "Couldn't $cleanAction.$unchanged Try again.",
        retryable: true,
      );
    }

    final httpMatch =
        _httpFailurePattern.firstMatch(unwrapped) ??
        _kernelHttpPattern.firstMatch(unwrapped);
    if (httpMatch != null) {
      final statusCode = int.tryParse(httpMatch.group(1) ?? '');
      final body = (httpMatch.group(2) ?? '').trim();
      return _formatHttpFailure(
        action: cleanAction,
        statusCode: statusCode,
        body: body,
        rawDiagnostics: raw,
        nothingChanged: nothingChanged,
        fallbackSummary: fallbackSummary,
      );
    }

    if (_noViewPublishedPattern.hasMatch(unwrapped)) {
      return FriendlyError(
        summary:
            "Couldn't $cleanAction.$unchanged This screen isn't ready yet. Try again in a moment.",
        technicalDetails: capDiagnostics(raw),
        retryable: true,
      );
    }

    if (_orleansTimeoutPattern.hasMatch(unwrapped)) {
      return FriendlyError(
        summary:
            "Couldn't $cleanAction.$unchanged The request timed out. Try again.",
        technicalDetails: capDiagnostics(raw),
        retryable: true,
      );
    }

    if (networkErrorPattern.hasMatch(unwrapped)) {
      return FriendlyError(
        summary:
            "Couldn't $cleanAction.$unchanged Check your connection and try again.",
        technicalDetails: capDiagnostics(raw),
        retryable: true,
      );
    }

    if (looksLikeJson(unwrapped)) {
      final problem = tryParseProblemDetails(unwrapped);
      if (problem != null) {
        return _formatHttpFailure(
          action: cleanAction,
          statusCode: problem.status,
          body: unwrapped,
          rawDiagnostics: raw,
          nothingChanged: nothingChanged,
          explicitDetail: problem.detail ?? problem.title,
          fallbackSummary: fallbackSummary,
        );
      }
    }

    final safeMessage = firstSafeHumanMessage([unwrapped]);
    if (safeMessage != null && !looksLikeJson(safeMessage)) {
      final sentence = safeMessage.endsWith('.')
          ? safeMessage
          : '$safeMessage.';
      return FriendlyError(
        summary: normalizeSingleLine(
          "Couldn't $cleanAction.$unchanged $sentence",
        ),
        technicalDetails: capDiagnostics(raw),
        retryable: true,
      );
    }

    return FriendlyError(
      summary: fallbackSummary ?? "Couldn't $cleanAction.$unchanged Try again.",
      technicalDetails: capDiagnostics(raw),
      retryable: true,
    );
  }

  static FriendlyError _formatGrpcError(
    GrpcError error, {
    required String action,
    required bool nothingChanged,
  }) {
    final unchanged = nothingChanged ? ' Nothing changed.' : '';
    final details = capDiagnostics(error.toString());
    return switch (error.code) {
      StatusCode.deadlineExceeded => FriendlyError(
        summary:
            "Couldn't $action.$unchanged The request timed out. Try again.",
        technicalDetails: details,
        retryable: true,
      ),
      StatusCode.unavailable => FriendlyError(
        summary:
            "Couldn't $action.$unchanged The service isn't reachable right now. Check your connection and try again.",
        technicalDetails: details,
        retryable: true,
      ),
      StatusCode.unauthenticated => FriendlyError(
        summary: "Couldn't $action.$unchanged Sign in again and try once more.",
        technicalDetails: details,
        retryable: false,
      ),
      StatusCode.permissionDenied => FriendlyError(
        summary:
            "Couldn't $action.$unchanged You don't have permission for this right now.",
        technicalDetails: details,
        retryable: false,
      ),
      StatusCode.notFound => FriendlyError(
        summary:
            "Couldn't $action.$unchanged This item or service isn't available right now.",
        technicalDetails: details,
        retryable: false,
      ),
      StatusCode.resourceExhausted => FriendlyError(
        summary:
            "Couldn't $action.$unchanged Too many requests right now. Wait a moment and try again.",
        technicalDetails: details,
        retryable: true,
      ),
      _ => FriendlyError(
        summary: "Couldn't $action.$unchanged Try again.",
        technicalDetails: details,
        retryable: true,
      ),
    };
  }

  static FriendlyError _formatHttpFailure({
    required String action,
    required int? statusCode,
    required String body,
    required String rawDiagnostics,
    required bool nothingChanged,
    String? explicitDetail,
    String? fallbackSummary,
  }) {
    final problem = tryParseProblemDetails(body);
    final resolvedStatus = statusCode ?? problem?.status;
    final candidates = <String?>[
      explicitDetail,
      problem?.detail,
      if (problem?.title != null && !isGenericHttpTitle(problem!.title!))
        problem.title,
      if (!looksLikeJson(body)) body,
    ];
    final safeDetail = firstSafeHumanMessage(candidates);

    final baseSummary =
        fallbackSummary ??
        statusSummary(action, resolvedStatus, nothingChanged: nothingChanged);
    final summary =
        safeDetail != null &&
            resolvedStatus != null &&
            resolvedStatus >= 400 &&
            resolvedStatus < 500
        ? normalizeSingleLine(
            "Couldn't $action.${nothingChanged ? ' Nothing changed.' : ''} "
            '${safeDetail.endsWith('.') ? safeDetail : '$safeDetail.'}',
          )
        : baseSummary;

    final retryable =
        resolvedStatus == null ||
        resolvedStatus == 408 ||
        resolvedStatus == 429 ||
        resolvedStatus >= 500;

    return FriendlyError(
      summary: summary,
      technicalDetails: capDiagnostics(rawDiagnostics),
      statusCode: resolvedStatus,
      retryable: retryable,
    );
  }
}
