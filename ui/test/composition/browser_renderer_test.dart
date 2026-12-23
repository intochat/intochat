import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  testWidgets('webbrowser ViewHost renders title fallback without throwing', (
    tester,
  ) async {
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: ViewHost(
            kind: 'webbrowser',
            name: 'workspace/app/browser',
            overrides: ViewHostOverrides(
              knowsApp: (_) => false,
              load: (_, _) async => const WebBrowserPayload(
                title: 'Customer Researcher',
                uri: 'https://example.test/',
              ),
              onAction: (_) async => null,
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('Customer Researcher'), findsOneWidget);
    expect(tester.takeException(), isNull);
    await tester.pumpWidget(const SizedBox());
  });

  testWidgets('webbrowser ViewHost falls back to uri when title is empty', (
    tester,
  ) async {
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: ViewHost(
            kind: 'webbrowser',
            name: 'workspace/app/browser',
            overrides: ViewHostOverrides(
              knowsApp: (_) => false,
              load: (_, _) async =>
                  const WebBrowserPayload(uri: 'https://intended.example/'),
              onAction: (_) async => null,
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('https://intended.example/'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
}
