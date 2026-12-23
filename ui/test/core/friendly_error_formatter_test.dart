import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:grpc/grpc.dart' show GrpcError;
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  group('FriendlyErrorFormatter', () {
    test('returns FriendlyError instances unchanged', () {
      const existing = FriendlyError(
        summary: 'Already friendly',
        technicalDetails: 'details',
        statusCode: 400,
        retryable: false,
      );

      expect(
        FriendlyErrorFormatter.format(existing, action: 'do thing'),
        same(existing),
      );
    });

    test('maps UiRequestException HTTP status codes cleanly', () {
      final unauth = FriendlyErrorFormatter.format(
        UiRequestException('GET', '/session', 401, 'unauthorized'),
        action: 'open this conversation',
      );
      expect(
        unauth.summary,
        "Couldn't open this conversation. Sign in again and retry.",
      );
      expect(unauth.statusCode, 401);
      expect(unauth.retryable, isFalse);

      final forbidden = FriendlyErrorFormatter.format(
        UiRequestException('POST', '/ai/calls/start', 403, 'forbidden'),
        action: 'start the video call',
      );
      expect(
        forbidden.summary,
        "You don't have permission to start the video call.",
      );
      expect(forbidden.statusCode, 403);
      expect(forbidden.retryable, isFalse);

      final notFound = FriendlyErrorFormatter.format(
        UiRequestException('GET', '/missing', 404, 'missing'),
        action: 'load the file',
      );
      expect(
        notFound.summary,
        "Couldn't load the file. That item wasn't found.",
      );
      expect(notFound.statusCode, 404);
      expect(notFound.retryable, isFalse);

      final rateLimited = FriendlyErrorFormatter.format(
        UiRequestException('POST', '/send', 429, 'slow down'),
        action: 'send your message',
      );
      expect(
        rateLimited.summary,
        'Too many requests. Wait a moment and try again.',
      );
      expect(rateLimited.statusCode, 429);
      expect(rateLimited.retryable, isTrue);

      final serverErr = FriendlyErrorFormatter.format(
        UiRequestException(
          'POST',
          '/ai/calls/start',
          500,
          'System.UnauthorizedAccessException at Internal.Stack',
        ),
        action: 'start the video call',
      );
      expect(
        serverErr.summary,
        "Couldn't start the video call. The server hit an error. Try again.",
      );
      expect(serverErr.summary, isNot(contains('System.')));
      expect(serverErr.statusCode, 500);
      expect(serverErr.retryable, isTrue);
      expect(
        serverErr.technicalDetails,
        contains('UnauthorizedAccessException'),
      );
    });

    test('maps TimeoutException cleanly', () {
      final timeout = FriendlyErrorFormatter.format(
        TimeoutException(
          'POST /ai/calls/start timed out',
          const Duration(seconds: 20),
        ),
        action: 'start the voice call',
      );
      expect(
        timeout.summary,
        "Couldn't start the voice call. The request timed out. Try again.",
      );
      expect(timeout.retryable, isTrue);
    });

    test('formats GrpcError status codes cleanly', () {
      final unavailable = FriendlyErrorFormatter.format(
        const GrpcError.unavailable('connect failed'),
        action: 'refresh this conversation',
      );
      expect(
        unavailable.summary,
        "Couldn't refresh this conversation. IntoChat is temporarily unreachable. Try again.",
      );
      expect(unavailable.retryable, isTrue);

      final deadline = FriendlyErrorFormatter.format(
        const GrpcError.deadlineExceeded('timed out'),
        action: 'send your message',
      );
      expect(
        deadline.summary,
        "Couldn't send your message. The request timed out. Try again.",
      );
      expect(deadline.retryable, isTrue);

      final unauth = FriendlyErrorFormatter.format(
        const GrpcError.unauthenticated('expired'),
        action: 'open this conversation',
      );
      expect(
        unauth.summary,
        "Couldn't open this conversation. Sign in again and retry.",
      );
      expect(unauth.retryable, isFalse);
    });

    test('caps huge technical details and uses fallback summary', () {
      final hugeError = StateError('x' * 2500);
      final result = FriendlyErrorFormatter.format(
        hugeError,
        action: 'save changes',
        fallbackSummary: 'Custom fallback summary.',
      );

      expect(result.summary, 'Custom fallback summary.');
      expect(result.technicalDetails, hasLength(2003));
      expect(result.technicalDetails, endsWith('...'));
      expect(result.retryable, isTrue);
    });
  });
}
