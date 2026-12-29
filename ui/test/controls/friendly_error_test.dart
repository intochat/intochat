import 'dart:async';
import 'dart:convert';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:grpc/grpc.dart' show GrpcError;

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/errors/friendly_error_formatter.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';

void main() {
  group('FriendlyErrorFormatter', () {
    test('formats TimeoutException without false Nothing changed claim or em-dashes', () {
      final result = FriendlyErrorFormatter.format(
        TimeoutException('Timed out after 10s'),
        action: 'save your profile',
      );
      expect(
        result.summary,
        "Couldn't save your profile. The request timed out. Check whether it completed before trying again.",
      );
      expect(result.summary, isNot(contains('Nothing changed.')));
      expect(result.summary, isNot(contains('\u2014')));
      expect(result.retryable, isTrue);
      expect(result.technicalDetails, contains('TimeoutException'));
    });

    test('never claims Nothing changed on Orleans timeout or gRPC deadlineExceeded', () {
      final orleans = FriendlyErrorFormatter.format(
        StateError('Response did not arrive on time in 00:00:30'),
        action: 'complete that action',
        nothingChanged: true,
      );
      expect(orleans.summary, isNot(contains('Nothing changed.')));
      expect(
        orleans.summary,
        contains('Check whether it completed before trying again.'),
      );

      final grpcTimeout = FriendlyErrorFormatter.format(
        const GrpcError.deadlineExceeded('deadline exceeded'),
        action: 'complete that action',
        nothingChanged: true,
      );
      expect(grpcTimeout.summary, isNot(contains('Nothing changed.')));
      expect(
        grpcTimeout.summary,
        contains('Check whether it completed before trying again.'),
      );
    });

    test('formats KernelClient HTTP 400 with capitalized detail and pre-commit Nothing changed', () {
      final result = FriendlyErrorFormatter.format(
        StateError('Act chat.screen.send failed with HTTP 400: bad value'),
        action: 'send your message',
      );
      expect(result.statusCode, 400);
      expect(result.summary, isNot(contains('HTTP 400')));
      expect(result.summary, isNot(contains('StateError')));
      expect(
        result.summary,
        "Couldn't send your message. Nothing changed. Bad value.",
      );
      expect(
        result.technicalDetails,
        contains('Act chat.screen.send failed with HTTP 400: bad value'),
      );
    });

    test('formats HTTP 429 without em-dashes, omits Nothing changed by default, and keeps retryable true', () {
      final result = FriendlyErrorFormatter.format(
        Exception('POST /api/chat failed: 429 Too Many Requests'),
        action: 'send your message',
      );
      expect(result.statusCode, 429);
      expect(result.retryable, isTrue);
      expect(result.summary, isNot(contains('\u2014')));
      expect(result.summary, isNot(contains('Nothing changed.')));
      expect(result.summary, isNot(contains('429')));
    });

    test('formats HTTP 500 and hides stack traces from inline summary', () {
      final result = FriendlyErrorFormatter.format(
        StateError(
          'Screen files returned HTTP 500: System.NullReferenceException\n   at Foo.Bar()',
        ),
        action: 'load files',
        nothingChanged: true,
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

    test('redacts CLR stack traces in production and preserves ProblemDetails traceId', () {
      final payload = jsonEncode({
        'status': 500,
        'title': 'Internal Server Error',
        'detail': 'System.NullReferenceException\n   at Foo.Bar()',
        'traceId': '00-abc123def456-01',
      });
      final result = FriendlyErrorFormatter.format(
        payload,
        action: 'save changes',
        redactForProduction: true,
      );
      expect(result.statusCode, 500);
      expect(result.summary, isNot(contains('Nothing changed.')));
      expect(result.technicalDetails, contains('HTTP 500'));
      expect(
        result.technicalDetails,
        contains('Reference: 00-abc123def456-01'),
      );
      expect(
        result.technicalDetails,
        isNot(contains('NullReferenceException')),
      );
    });

    test('formats gRPC unavailable and permissionDenied errors', () {
      final unavailable = FriendlyErrorFormatter.format(
        const GrpcError.unavailable('connect refused'),
        action: 'sync devices',
      );
      expect(unavailable.retryable, isTrue);
      expect(unavailable.summary, contains("Couldn't sync devices."));
      expect(unavailable.summary, isNot(contains('Nothing changed.')));
      expect(unavailable.summary, isNot(contains('GrpcError')));

      final denied = FriendlyErrorFormatter.format(
        const GrpcError.permissionDenied('forbidden'),
        action: 'open vault',
      );
      expect(denied.retryable, isFalse);
      expect(denied.summary, contains('Nothing changed.'));
      expect(denied.summary, contains("don't have permission"));
      expect(denied.technicalDetails, contains('forbidden'));
    });

    test('formats network SocketException cleanly and omits Nothing changed on dropped sessions', () {
      final result = FriendlyErrorFormatter.format(
        Exception('SocketException: Connection refused (OS Error: 111)'),
        action: 'keep the voice call connected',
        nothingChanged: false,
      );
      expect(
        result.summary,
        "Couldn't keep the voice call connected. Check your connection and try again.",
      );
      expect(result.summary, isNot(contains('Nothing changed.')));
      expect(result.summary, isNot(contains('SocketException')));
      expect(result.technicalDetails, contains('SocketException'));
    });

    test('formats No view published errors cleanly', () {
      final result = FriendlyErrorFormatter.format(
        StateError('No view published for files.'),
        action: 'load files',
        nothingChanged: true,
      );
      expect(result.summary, contains("This screen isn't ready yet."));
      expect(result.summary, isNot(contains('No view published')));
      expect(result.technicalDetails, contains('No view published for files.'));
    });
  });

  group('IcErrorBanner & IcErrorBoundaryCard', () {
    testWidgets(
      'IcErrorBanner uses canonical warning icon and shows summary, retry, and Details dialog',
      (tester) async {
        expect(IcIcon.resolvePhosphorAsset('warning'), isNotNull);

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
                child: IcErrorBanner(
                  title: 'Action failed',
                  summary: error.summary,
                  technicalDetails: error.technicalDetails,
                  statusCode: error.statusCode,
                  retryable: error.retryable,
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
        final icons = tester.widgetList<IcIcon>(find.byType(IcIcon));
        expect(icons.any((icon) => icon.name == 'warning'), isTrue);
        expect(icons.any((icon) => icon.name == 'alert-circle'), isFalse);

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

    testWidgets(
      'IcErrorBoundaryCard uses canonical warning icon and renders summary, Try again, and Details',
      (tester) async {
        var retried = false;
        final error = FriendlyErrorFormatter.format(
          TimeoutException('gateway timeout'),
          action: 'load files',
        );

        await tester.pumpWidget(
          IcRootApp(
            home: IcErrorBoundaryCard(
              title: 'Could not load files',
              summary: error.summary,
              technicalDetails: error.technicalDetails,
              statusCode: error.statusCode,
              onRetry: () => retried = true,
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Could not load files'), findsOneWidget);
        expect(find.text(error.summary), findsOneWidget);
        expect(find.textContaining('TimeoutException'), findsNothing);
        final icons = tester.widgetList<IcIcon>(find.byType(IcIcon));
        expect(icons.any((icon) => icon.name == 'warning'), isTrue);
        expect(icons.any((icon) => icon.name == 'alert-circle'), isFalse);

        await tester.tap(find.text('Try again'));
        await tester.pump();
        expect(retried, isTrue);

        await tester.tap(find.text('Details'));
        await tester.pumpAndSettle();
        expect(find.text('Technical details'), findsOneWidget);
        expect(find.textContaining('gateway timeout'), findsOneWidget);
      },
    );
  });
}
