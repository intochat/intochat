import 'dart:async';

import 'package:flutter/foundation.dart' show immutable, kReleaseMode;
import 'package:grpc/grpc.dart' show GrpcError, StatusCode;

import 'package:intochat_os_flutter_shell/runtime/errors/friendly_error_formatter_helpers.dart';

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

  /// Formats [error] into a plain-language [FriendlyError].
  ///
  /// When [nothingChanged] is omitted (`null`), `"Nothing changed."` is only
  /// asserted for deterministic pre-commit rejections (`400`/`401`/`403`/`404`
  /// and equivalent gRPC status codes). Timeouts never claim `"Nothing changed."`
  /// because an Orleans grain turn or side effect may still have committed.
  static FriendlyError format(
    Object error, {
    required String action,
    String? fallbackSummary,
    bool? nothingChanged,
    bool? redactForProduction,
  }) {
    if (error is FriendlyError) return error;

    final redact = redactForProduction ?? kReleaseMode;
    final cleanAction = action.trim().isEmpty
        ? 'complete that request'
        : action.trim();
    final explicitUnchanged = nothingChanged == true ? ' Nothing changed.' : '';

    if (error is TimeoutException) {
      return FriendlyError(
        summary:
            "Couldn't $cleanAction. The request timed out. Check whether it completed before trying again.",
        technicalDetails: formatDiagnostics(
          error.toString(),
          redactForProduction: redact,
        ),
        retryable: true,
      );
    }

    if (error is GrpcError) {
      return _formatGrpcError(
        error,
        action: cleanAction,
        nothingChanged: nothingChanged,
        redactForProduction: redact,
      );
    }

    final raw = error.toString().trim();
    final unwrapped = stripDartErrorPrefixes(raw);

    if (unwrapped.isEmpty) {
      return FriendlyError(
        summary:
            fallbackSummary ??
            "Couldn't $cleanAction.$explicitUnchanged Try again.",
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
        redactForProduction: redact,
        fallbackSummary: fallbackSummary,
      );
    }

    if (_noViewPublishedPattern.hasMatch(unwrapped)) {
      return FriendlyError(
        summary:
            "Couldn't $cleanAction.$explicitUnchanged This screen isn't ready yet. Try again in a moment.",
        technicalDetails: formatDiagnostics(raw, redactForProduction: redact),
        retryable: true,
      );
    }

    if (_orleansTimeoutPattern.hasMatch(unwrapped)) {
      return FriendlyError(
        summary:
            "Couldn't $cleanAction. The request timed out. Check whether it completed before trying again.",
        technicalDetails: formatDiagnostics(raw, redactForProduction: redact),
        retryable: true,
      );
    }

    if (networkErrorPattern.hasMatch(unwrapped)) {
      return FriendlyError(
        summary:
            "Couldn't $cleanAction.$explicitUnchanged Check your connection and try again.",
        technicalDetails: formatDiagnostics(raw, redactForProduction: redact),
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
          redactForProduction: redact,
          explicitDetail: problem.detail ?? problem.title,
          fallbackSummary: fallbackSummary,
        );
      }
    }

    final safeMessage = firstSafeHumanMessage([unwrapped]);
    if (safeMessage != null && !looksLikeJson(safeMessage)) {
      final sentence = capitalizeSentence(safeMessage);
      return FriendlyError(
        summary: normalizeSingleLine(
          "Couldn't $cleanAction.$explicitUnchanged $sentence",
        ),
        technicalDetails: formatDiagnostics(raw, redactForProduction: redact),
        retryable: true,
      );
    }

    return FriendlyError(
      summary:
          fallbackSummary ??
          "Couldn't $cleanAction.$explicitUnchanged Try again.",
      technicalDetails: formatDiagnostics(raw, redactForProduction: redact),
      retryable: true,
    );
  }

  static FriendlyError _formatGrpcError(
    GrpcError error, {
    required String action,
    required bool? nothingChanged,
    required bool redactForProduction,
  }) {
    final details = formatDiagnostics(
      error.toString(),
      redactForProduction: redactForProduction,
    );
    if (error.code == StatusCode.deadlineExceeded) {
      return FriendlyError(
        summary:
            "Couldn't $action. The request timed out. Check whether it completed before trying again.",
        technicalDetails: details,
        retryable: true,
      );
    }
    final isPreCommit =
        error.code == StatusCode.unauthenticated ||
        error.code == StatusCode.permissionDenied ||
        error.code == StatusCode.notFound ||
        error.code == StatusCode.invalidArgument ||
        error.code == StatusCode.failedPrecondition;
    final unchanged = (nothingChanged ?? isPreCommit)
        ? ' Nothing changed.'
        : '';

    return switch (error.code) {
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
      StatusCode.invalidArgument ||
      StatusCode.failedPrecondition => FriendlyError(
        summary: "Couldn't $action.$unchanged Check your input and try again.",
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
    required bool? nothingChanged,
    required bool redactForProduction,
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

    final assertUnchanged =
        resolvedStatus != 408 &&
        (nothingChanged ?? isPreCommitRejectionStatus(resolvedStatus));
    final unchanged = assertUnchanged ? ' Nothing changed.' : '';

    final summary =
        safeDetail != null &&
            resolvedStatus != null &&
            resolvedStatus >= 400 &&
            resolvedStatus < 500 &&
            resolvedStatus != 408
        ? normalizeSingleLine(
            "Couldn't $action.$unchanged ${capitalizeSentence(safeDetail)}",
          )
        : baseSummary;

    final retryable =
        resolvedStatus == null ||
        resolvedStatus == 408 ||
        resolvedStatus == 429 ||
        resolvedStatus >= 500;

    return FriendlyError(
      summary: summary,
      technicalDetails: formatDiagnostics(
        rawDiagnostics,
        redactForProduction: redactForProduction,
        statusCode: resolvedStatus,
        traceId: problem?.traceId,
      ),
      statusCode: resolvedStatus,
      retryable: retryable,
    );
  }
}
