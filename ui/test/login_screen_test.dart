import 'dart:async';

import 'package:intochat_os_flutter_shell/auth/login_screen.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:naked_ui/naked_ui.dart';

void main() {
  testWidgets(
    'registration validates confirmation before sending credentials',
    (tester) async {
      var calls = 0;
      await tester.pumpWidget(
        MaterialApp(
          home: LoginScreen(
            onSubmit: (_, _) async => null,
            onRegister: (_, _) async {
              calls++;
              return null;
            },
          ),
        ),
      );
      await tester.tap(find.text('Create account'));
      await tester.pumpAndSettle();
      await tester.enterText(find.byKey(const Key('login-username')), 'alice');
      await tester.enterText(
        find.byKey(const Key('login-password')),
        'long-password-123',
      );
      await tester.ensureVisible(find.byKey(const Key('login-submit')));
      await tester.tap(find.byKey(const Key('login-submit')));
      await tester.pumpAndSettle();
      expect(calls, 0);
      expect(find.text('Confirm your password.'), findsOneWidget);
      await tester.enterText(
        find.byKey(const Key('login-confirm-password')),
        'different-password',
      );
      await tester.ensureVisible(find.byKey(const Key('login-submit')));
      await tester.tap(find.byKey(const Key('login-submit')));
      await tester.pumpAndSettle();
      expect(find.text('Passwords do not match.'), findsOneWidget);
      expect(calls, 0);
      await tester.enterText(
        find.byKey(const Key('login-confirm-password')),
        'long-password-123',
      );
      await tester.ensureVisible(find.byKey(const Key('login-submit')));
      await tester.tap(find.byKey(const Key('login-submit')));
      await tester.pumpAndSettle();
      expect(calls, 1);
    },
  );

  testWidgets(
    'failed request restores controls and permits retry without leaking exception',
    (tester) async {
      var calls = 0;
      final response = Completer<String?>();
      await tester.pumpWidget(
        MaterialApp(
          home: LoginScreen(
            onSubmit: (_, _) {
              calls++;
              return response.future;
            },
          ),
        ),
      );
      await tester.enterText(find.byKey(const Key('login-username')), 'alice');
      await tester.enterText(
        find.byKey(const Key('login-password')),
        'password',
      );
      await tester.ensureVisible(find.byKey(const Key('login-submit')));
      await tester.tap(find.byKey(const Key('login-submit')));
      await tester.pump();
      expect(
        tester
            .widget<UiMixButton>(find.byKey(const Key('login-submit')))
            .onPressed,
        isNull,
      );
      expect(calls, 1);
      response.completeError(Exception('secret backend details'));
      await tester.pumpAndSettle();
      expect(find.text('Unable to connect. Please try again.'), findsOneWidget);
      expect(
        tester
            .widget<UiMixButton>(find.byKey(const Key('login-submit')))
            .onPressed,
        isNotNull,
      );
      expect(find.textContaining('secret backend'), findsNothing);
      final errorText = tester.widget<Text>(
        find.byKey(const Key('login-error')),
      );
      expect(
        errorText.style?.color,
        UiColors.of(tester.element(find.byKey(const Key('login-error'))))
            .strong,
      );
    },
  );

  testWidgets('password reveal retains input and sign in autofill hints', (
    tester,
  ) async {
    await tester.pumpWidget(
      MaterialApp(
        home: LoginScreen(onSubmit: (_, _) async => 'Sign in failed.'),
      ),
    );
    await tester.enterText(find.byKey(const Key('login-password')), 'password');
    expect(
      tester
          .widget<NakedTextField>(
            find.descendant(
              of: find.byKey(const Key('login-password')),
              matching: find.byType(NakedTextField),
            ),
          )
          .obscureText,
      isTrue,
    );
    await tester.tap(find.byTooltip('Show password'));
    await tester.pump();
    final field = tester.widget<NakedTextField>(
      find.descendant(
        of: find.byKey(const Key('login-password')),
        matching: find.byType(NakedTextField),
      ),
    );
    expect(field.obscureText, isFalse);
    expect(field.controller!.text, 'password');
    expect(field.autofillHints, contains(AutofillHints.password));
  });

  testWidgets(
    'google sign-in button invokes callback in login and register modes',
    (tester) async {
      var googleClicks = 0;
      await tester.pumpWidget(
        MaterialApp(
          home: LoginScreen(
            onSubmit: (_, _) async => null,
            onRegister: (_, _) async => null,
            onGoogleSignIn: () => googleClicks++,
          ),
        ),
      );
      expect(find.byKey(const Key('login-google')), findsOneWidget);
      expect(find.text('Continue with Google'), findsOneWidget);
      await tester.tap(find.byKey(const Key('login-google')));
      await tester.pump();
      expect(googleClicks, 1);

      await tester.tap(find.text('Create account'));
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('login-google')), findsOneWidget);
      await tester.tap(find.byKey(const Key('login-google')));
      await tester.pump();
      expect(googleClicks, 2);
    },
  );

  testWidgets(
    'emailMode validates email addresses and supports verification code challenge step',
    (tester) async {
      String? submittedEmail;
      String? verifiedCode;
      await tester.pumpWidget(
        MaterialApp(
          home: LoginScreen(
            emailMode: true,
            claimingGuestBrain: true,
            initialRegister: true,
            onSubmit: (_, _) async => null,
            onRegister: (email, _) async {
              submittedEmail = email;
              return null;
            },
          ),
        ),
      );
      expect(find.text('Save your Brain to an account'), findsOneWidget);
      await tester.enterText(
        find.byKey(const Key('login-username')),
        'not-an-email',
      );
      await tester.enterText(
        find.byKey(const Key('login-password')),
        'long-password-123',
      );
      await tester.enterText(
        find.byKey(const Key('login-confirm-password')),
        'long-password-123',
      );
      await tester.ensureVisible(find.byKey(const Key('login-submit')));
      await tester.tap(find.byKey(const Key('login-submit')));
      await tester.pumpAndSettle();
      expect(find.text('Enter a valid email address.'), findsOneWidget);
      expect(submittedEmail, isNull);

      await tester.enterText(
        find.byKey(const Key('login-username')),
        'user@intochat.io',
      );
      await tester.tap(find.byKey(const Key('login-submit')));
      await tester.pumpAndSettle();
      expect(submittedEmail, 'user@intochat.io');

      // Render OTP verification step.
      await tester.pumpWidget(
        MaterialApp(
          home: LoginScreen(
            emailMode: true,
            onSubmit: (_, _) async => null,
            onVerifyCode: (code) async {
              verifiedCode = code;
              return null;
            },
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('Enter verification code'), findsOneWidget);
      await tester.enterText(
        find.byKey(const Key('login-verification-code')),
        '123456',
      );
      await tester.tap(find.byKey(const Key('login-submit')));
      await tester.pumpAndSettle();
      expect(verifiedCode, '123456');
    },
  );

  testWidgets(
    'closed self-registration displays invite-only contact notice instead of Create account link',
    (tester) async {
      await tester.pumpWidget(
        MaterialApp(
          home: LoginScreen(emailMode: true, onSubmit: (_, _) async => null),
        ),
      );
      expect(find.text('Create account'), findsNothing);
      expect(find.byKey(const Key('login-invite-only-notice')), findsOneWidget);
      expect(find.textContaining('vlad@intochat.io'), findsOneWidget);
    },
  );

  test(
    'AuthCapabilities detects cloudAuth even when selfRegister is closed',
    () {
      final closedCloud = AuthCapabilities.fromJson(const {
        'passwordLogin': true,
        'selfRegister': false,
        'googleSignIn': true,
        'basicBootstrap': false,
      });
      expect(closedCloud.cloudAuth, isTrue);
      expect(closedCloud.selfRegister, isFalse);

      final explicitCloud = AuthCapabilities.fromJson(const {
        'passwordLogin': true,
        'selfRegister': false,
        'googleSignIn': false,
        'basicBootstrap': false,
        'cloudAuth': true,
      });
      expect(explicitCloud.cloudAuth, isTrue);

      final localOs = AuthCapabilities.fromJson(const {
        'passwordLogin': true,
        'selfRegister': false,
        'googleSignIn': false,
        'basicBootstrap': true,
      });
      expect(localOs.cloudAuth, isFalse);
    },
  );
}
