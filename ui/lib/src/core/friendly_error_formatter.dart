import 'dart:async';

import 'package:grpc/grpc.dart' show GrpcError, StatusCode;

import 'ui_client.dart';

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
  static const int _maxDetailsLength = 2000;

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
        technicalDetails: _cap(error.toString()),
        retryable: true,
      );
    }

    if (error is GrpcError) {
      return _fromGrpc(error, cleanAction, fallbackSummary);
    }

    if (error is UiRequestException) {
      return _fromHttp(error, cleanAction, fallbackSummary);
    }

    return FriendlyError(
      summary: fallbackSummary ?? "Couldn't $cleanAction. Try again.",
      technicalDetails: _cap(error.toString()),
      retryable: true,
    );
  }

  static FriendlyError _fromGrpc(
    GrpcError error,
    String action,
    String? fallback,
  ) {
    final (summary, retryable) = switch (error.code) {
      StatusCode.unauthenticated => (
        "Couldn't $action. Sign in again and retry.",
        false,
      ),
      StatusCode.permissionDenied => (
        "You don't have permission to $action.",
        false,
      ),
      StatusCode.notFound => ("Couldn't $action. That item wasn't found.", false),
      StatusCode.deadlineExceeded => (
        "Couldn't $action. The request timed out. Try again.",
        true,
      ),
      StatusCode.unavailable => (
        "Couldn't $action. IntoChat is temporarily unreachable. Try again.",
        true,
      ),
      _ => (fallback ?? "Couldn't $action. Try again.", true),
    };
    return FriendlyError(
      summary: summary,
      technicalDetails: _cap(error.toString()),
      statusCode: error.code,
      retryable: retryable,
    );
  }

  static FriendlyError _fromHttp(
    UiRequestException error,
    String action,
    String? fallback,
  ) {
    final code = error.statusCode;
    final (summary, retryable) = switch (code) {
      401 => ("Couldn't $action. Sign in again and retry.", false),
      403 => ("You don't have permission to $action.", false),
      404 => ("Couldn't $action. That item wasn't found.", false),
      408 || 504 => (
        "Couldn't $action. The request timed out. Try again.",
        true,
      ),
      429 => ("Too many requests. Wait a moment and try again.", true),
      >= 500 => (
        "Couldn't $action. The server hit an error. Try again.",
        true,
      ),
      _ => (fallback ?? "Couldn't $action. Try again.", true),
    };
    return FriendlyError(
      summary: summary,
      technicalDetails: _cap(error.toString()),
      statusCode: code,
      retryable: retryable,
    );
  }

  static String? _cap(String raw) {
    final trimmed = raw.trim();
    if (trimmed.isEmpty) return null;
    return trimmed.length <= _maxDetailsLength
        ? trimmed
        : '${trimmed.substring(0, _maxDetailsLength)}...';
  }
}
