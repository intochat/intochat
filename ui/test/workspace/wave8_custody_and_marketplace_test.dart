import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/interactive_chat_cards.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/workspace/vault/secure_credential_window.dart';

Widget _wrap(Widget child) {
  return MaterialApp(
    theme: UiTheme.light(null),
    home: Scaffold(body: Center(child: child)),
  );
}

void main() {
  group('Wave 8 §9: SecureCredentialWindow', () {
    testWidgets(
      'Enter seals secret, wipes controller, and returns opaque handle',
      (tester) async {
        String? sealedSecret;
        String? dialogResult;

        await tester.pumpWidget(
          _wrap(
            Builder(
              builder: (context) => FilledButton(
                key: const ValueKey('launch-window'),
                onPressed: () async {
                  dialogResult = await showSecureCredentialWindow(
                    context,
                    title: 'OpenAI API Key',
                    serviceName: 'openai.com',
                    onSeal: (secret) async {
                      sealedSecret = secret;
                      return 'secret://vault/openai-key';
                    },
                  );
                },
                child: const Text('Launch'),
              ),
            ),
          ),
        );

        await tester.tap(find.byKey(const ValueKey('launch-window')));
        await tester.pumpAndSettle();

        expect(find.text(kRing0CustodyBadge), findsOneWidget);
        final inputFinder = find.byKey(
          const ValueKey('secure-credential-input'),
        );
        expect(inputFinder, findsOneWidget);

        await tester.enterText(inputFinder, 'sk-live-top-secret-value');
        await tester.testTextInput.receiveAction(TextInputAction.done);
        await tester.pumpAndSettle();

        expect(sealedSecret, 'sk-live-top-secret-value');
        expect(dialogResult, 'secret://vault/openai-key');
        expect(
          find.byKey(const ValueKey('secure-credential-window')),
          findsNothing,
        );
      },
    );

    testWidgets('Escape wipes controller and cancels cleanly with null', (
      tester,
    ) async {
      var sealCalled = false;
      String? dialogResult = 'sentinel';

      await tester.pumpWidget(
        _wrap(
          Builder(
            builder: (context) => FilledButton(
              key: const ValueKey('launch-window'),
              onPressed: () async {
                dialogResult = await showSecureCredentialWindow(
                  context,
                  title: 'GitHub Token',
                  onSeal: (secret) async {
                    sealCalled = true;
                    return 'secret://vault/gh';
                  },
                );
              },
              child: const Text('Launch'),
            ),
          ),
        ),
      );

      await tester.tap(find.byKey(const ValueKey('launch-window')));
      await tester.pumpAndSettle();

      final inputFinder = find.byKey(const ValueKey('secure-credential-input'));
      await tester.enterText(inputFinder, 'ghp_should_be_wiped');
      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pumpAndSettle();

      expect(sealCalled, isFalse);
      expect(dialogResult, isNull);
      expect(
        find.byKey(const ValueKey('secure-credential-window')),
        findsNothing,
      );
    });
  });

  group('Wave 8 §9: ChatCredentialRequestCard & ChatAppInstallCard', () {
    testWidgets(
      'ChatCredentialRequestCard opens isolated secure window and submits handle',
      (tester) async {
        String? submittedHandle;

        await tester.pumpWidget(
          _wrap(
            Builder(
              builder: (context) => ChatCredentialRequestCard(
                title: 'Stripe Secret Key',
                serviceName: 'stripe.com',
                onSubmit: (handle) => submittedHandle = handle,
                onOpenSecureWindow: () => showSecureCredentialWindow(
                  context,
                  title: 'Stripe Secret Key',
                  serviceName: 'stripe.com',
                  onSeal: (secret) async => 'secret://vault/stripe',
                ),
              ),
            ),
          ),
        );

        await tester.tap(
          find.byKey(const ValueKey('chat-credential-open-window')),
        );
        await tester.pumpAndSettle();

        await tester.enterText(
          find.byKey(const ValueKey('secure-credential-input')),
          'rk_live_123',
        );
        await tester.tap(find.byKey(const ValueKey('secure-credential-seal')));
        await tester.pumpAndSettle();

        expect(submittedHandle, 'secret://vault/stripe');
        expect(
          find.byKey(const ValueKey('chat-credential-submitted')),
          findsOneWidget,
        );
      },
    );

    for (final width in [800.0, 320.0]) {
      testWidgets(
        'ChatAppInstallCard permissions + consent gate at ${width.toInt()}px width',
        (tester) async {
          tester.view.physicalSize = Size(width, 640);
          tester.view.devicePixelRatio = 1.0;
          addTearDown(tester.view.resetPhysicalSize);
          addTearDown(tester.view.resetDevicePixelRatio);

          var installedCount = 0;

          await tester.pumpWidget(
            _wrap(
              SizedBox(
                width: width,
                child: ChatAppInstallCard(
                  appName: 'Calendar Sync',
                  description: 'Reads upcoming meetings and creates reminders.',
                  permissions: const [
                    'calendar:read',
                    'notifications:write',
                    'vault:secret:google',
                  ],
                  onInstall: () => installedCount++,
                ),
              ),
            ),
          );
          await tester.pumpAndSettle();

          expect(find.text('calendar:read'), findsOneWidget);
          expect(find.text('notifications:write'), findsOneWidget);
          expect(find.text('vault:secret:google'), findsOneWidget);

          // Install button must be disabled before consent checkbox is checked.
          final installBtn = find.byKey(const ValueKey('chat-app-install-btn'));
          expect(tester.widget<FilledButton>(installBtn).onPressed, isNull);
          await tester.tap(installBtn);
          await tester.pump();
          expect(installedCount, 0);

          // Check consent checkbox -> install button enables and triggers onInstall.
          await tester.tap(
            find.byKey(const ValueKey('chat-app-install-consent')),
          );
          await tester.pumpAndSettle();

          expect(tester.widget<FilledButton>(installBtn).onPressed, isNotNull);
          await tester.tap(installBtn);
          await tester.pump();
          expect(installedCount, 1);
          expect(tester.takeException(), isNull);
        },
      );
    }
  });
}
