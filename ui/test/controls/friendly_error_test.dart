import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:grpc/grpc.dart' show GrpcError;

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';

void main() {
  group('FriendlyErrorFormatter', () {
    test('formats TimeoutException with plain language and no em-dashes', () {
      final result = FriendlyErrorFormatter.format(
        TimeoutException('Timed out after 10s'),
        action: 'save your profile',
      );
      expect(
        result.summary,
        "Couldn't save your profile. Nothing changed. The request timed out. Try again.",
      );
      expect(result.summary, isNot(contains('\u2014')));
      expect(result.retryable, isTrue);
      expect(result.technicalDetails, contains('TimeoutException'));
    });

    test(
      'formats KernelClient HTTP 400 without exposing HTTP status inline',
      () {
        final result = FriendlyErrorFormatter.format(
          StateError('Act chat.screen.send failed with HTTP 400: bad value'),
          action: 'send your message',
        );
        expect(result.statusCode, 400);
        expect(result.summary, isNot(contains('HTTP 400')));
        expect(result.summary, isNot(contains('StateError')));
        expect(
          result.summary,
          "Couldn't send your message. Nothing changed. bad value.",
        );
        expect(
          result.technicalDetails,
          contains('Act chat.screen.send failed with HTTP 400: bad value'),
        );
      },
    );

    test('formats HTTP 429 without em-dashes and keeps retryable true', () {
      final result = FriendlyErrorFormatter.format(
        Exception('POST /api/chat failed: 429 Too Many Requests'),
        action: 'send your message',
      );
      expect(result.statusCode, 429);
      expect(result.retryable, isTrue);
      expect(result.summary, isNot(contains('\u2014')));
      expect(result.summary, contains('Nothing changed.'));
      expect(result.summary, isNot(contains('429')));
    });

    test('formats HTTP 500 and hides stack traces from inline summary', () {
      final result = FriendlyErrorFormatter.format(
        StateError(
          'Screen files returned HTTP 500: System.NullReferenceException\n   at Foo.Bar()',
        ),
        action: 'load files',
      );
      expect(result.statusCode, 500);
      expect(result.retryable, isTrue);
      expect(result.summary, isNot(contains('NullReferenceException')));
      expect(result.summary, isNot(contains('HTTP 500')));
      expect(
        result.summary,
        "Couldn't load files. Nothing changed. The server ran into an error. Try again.",
      );
      expect(result.technicalDetails, contains('NullReferenceException'));
    });

    test('formats gRPC unavailable and permissionDenied errors', () {
      final unavailable = FriendlyErrorFormatter.format(
        const GrpcError.unavailable('connect refused'),
        action: 'sync devices',
      );
      expect(unavailable.retryable, isTrue);
      expect(unavailable.summary, contains("Couldn't sync devices."));
      expect(unavailable.summary, contains('Nothing changed.'));
      expect(unavailable.summary, isNot(contains('GrpcError')));

      final denied = FriendlyErrorFormatter.format(
        const GrpcError.permissionDenied('forbidden'),
        action: 'open vault',
      );
      expect(denied.retryable, isFalse);
      expect(denied.summary, contains("don't have permission"));
      expect(denied.technicalDetails, contains('forbidden'));
    });

    test('formats network SocketException cleanly', () {
      final result = FriendlyErrorFormatter.format(
        Exception('SocketException: Connection refused (OS Error: 111)'),
        action: 'connect to your computer',
      );
      expect(
        result.summary,
        "Couldn't connect to your computer. Nothing changed. Check your connection and try again.",
      );
      expect(result.summary, isNot(contains('SocketException')));
      expect(result.technicalDetails, contains('SocketException'));
    });

    test('formats No view published errors cleanly', () {
      final result = FriendlyErrorFormatter.format(
        StateError('No view published for files.'),
        action: 'load files',
      );
      expect(result.summary, contains("This screen isn't ready yet."));
      expect(result.summary, isNot(contains('No view published')));
      expect(result.technicalDetails, contains('No view published for files.'));
    });
  });

  group('FriendlyErrorBanner & UiErrorBoundaryCard', () {
    testWidgets(
      'FriendlyErrorBanner shows summary, retry, and Details dialog',
      (tester) async {
        var retried = false;
        var dismissed = false;
        final error = FriendlyErrorFormatter.format(
          StateError('Screen ino returned HTTP 503'),
          action: 'refresh messages',
        );

        await tester.pumpWidget(
          IcRootApp(
            home: Center(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: FriendlyErrorBanner(
                  title: 'Action failed',
                  error: error,
                  onRetry: () => retried = true,
                  onDismiss: () => dismissed = true,
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Action failed'), findsOneWidget);
        expect(find.text(error.summary), findsOneWidget);
        expect(find.textContaining('HTTP 503'), findsNothing);

        await tester.tap(find.text('Try again'));
        await tester.pump();
        expect(retried, isTrue);

        await tester.tap(find.text('Details'));
        await tester.pumpAndSettle();
        expect(find.text('Technical details'), findsOneWidget);
        expect(
          find.textContaining('Screen ino returned HTTP 503'),
          findsOneWidget,
        );
        expect(find.text('Copy details'), findsOneWidget);

        await tester.tap(find.text('Close'));
        await tester.pumpAndSettle();
        expect(find.text('Technical details'), findsNothing);

        expect(dismissed, isFalse);
      },
    );

    testWidgets('UiErrorBoundaryCard renders summary, Try again, and Details', (
      tester,
    ) async {
      var retried = false;
      final error = FriendlyErrorFormatter.format(
        TimeoutException('gateway timeout'),
        action: 'load files',
      );

      await tester.pumpWidget(
        IcRootApp(
          home: UiErrorBoundaryCard(
            title: 'Could not load files',
            error: error,
            onRetry: () => retried = true,
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Could not load files'), findsOneWidget);
      expect(find.text(error.summary), findsOneWidget);
      expect(find.textContaining('TimeoutException'), findsNothing);

      await tester.tap(find.text('Try again'));
      await tester.pump();
      expect(retried, isTrue);

      await tester.tap(find.text('Details'));
      await tester.pumpAndSettle();
      expect(find.text('Technical details'), findsOneWidget);
      expect(find.textContaining('gateway timeout'), findsOneWidget);
    });
  });
}
