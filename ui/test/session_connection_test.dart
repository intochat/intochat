import 'dart:convert';

import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/auth/brain_session_gate.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

void main() {
  testWidgets(
    'unreachable session stays outside workspace and retry restores verified session',
    (tester) async {
      var offline = true;
      var shellBuilds = 0;
      await tester.pumpWidget(
        BrainSessionGate(
          readLocalAccount: (_) async => null,
          createClient: (_) => IntoChatOSUiClient(
            baseUri: Uri.parse('http://kernel'),
            httpClient: MockClient((request) async {
              if (offline) throw http.ClientException('network unavailable');
              if (request.url.path == '/auth/check') {
                return http.Response('', 204);
              }
              return http.Response(
                jsonEncode({
                  'principalId': 'alice',
                  'accountId': 'alice-account',
                  'brainId': 'alice-home',
                }),
                200,
              );
            }),
          ),
          builder: (client, _, _) {
            shellBuilds++;
            return MaterialApp(home: Text(client!.workspaceIdentity));
          },
        ),
      );
      await tester.pumpAndSettle();
      expect(shellBuilds, 0);
      expect(find.text('Unable to connect to your account.'), findsOneWidget);
      offline = false;
      await tester.tap(find.text('Retry'));
      await tester.pumpAndSettle();
      expect(find.text('alice|alice-account'), findsOneWidget);
      expect(shellBuilds, 1);
    },
  );

  testWidgets(
    'claimGuestBrain opens Cloud signup without calling /identity/logout and redirects to OS ticket on completion',
    (tester) async {
      var logoutCalls = 0;
      Uri? redirectedTo;
      Future<void> Function()? capturedClaim;

      await tester.pumpWidget(
        BrainSessionGate(
          isWebBrowser: true,
          readLocalAccount: (_) async => null,
          openRedirectUrl: (url) async {
            redirectedTo = url;
          },
          createClient: (_) => IntoChatOSUiClient(
            baseUri: Uri.parse('https://cloud.intochat.io'),
            httpClient: MockClient((request) async {
              if (request.url.path == '/auth/check') {
                return http.Response('', 204);
              }
              if (request.url.path == '/identity/logout') {
                logoutCalls++;
                return http.Response('', 204);
              }
              if (request.url.path == '/auth/capabilities') {
                return http.Response(
                  jsonEncode({
                    'passwordLogin': true,
                    'selfRegister': true,
                    'googleSignIn': true,
                    'basicBootstrap': false,
                  }),
                  200,
                );
              }
              if (request.url.path == '/auth/signup') {
                return http.Response(
                  jsonEncode({
                    'principalId': 'p-1',
                    'accountId': 'a-1',
                    'brainId': 'b-1',
                    'redirect': 'https://cloud.intochat.io/identity/external?t=test-ticket&returnUrl=%2F',
                  }),
                  200,
                );
              }
              return http.Response(
                jsonEncode({
                  'principalId': 'try-guest123',
                  'accountId': 'try-guest123',
                  'brainId': 'try-guest123',
                  'appId': 'guest',
                }),
                200,
              );
            }),
          ),
          builder: (_, _, _) => const SizedBox.shrink(),
          shellWithClaimBuilder: (client, _, _, claimGuestBrain) {
            capturedClaim = claimGuestBrain;
            return MaterialApp(
              home: Scaffold(
                body: ElevatedButton(
                  onPressed: () => claimGuestBrain(),
                  child: const Text('Save My Brain'),
                ),
              ),
            );
          },
        ),
      );
      await tester.pumpAndSettle();
      expect(capturedClaim, isNotNull);

      await tester.tap(find.text('Save My Brain'));
      await tester.pumpAndSettle();

      // Crucial invariant: /identity/logout MUST NOT be called when saving a guest brain!
      expect(logoutCalls, 0);
      expect(find.text('Save your Brain to an account'), findsOneWidget);

      await tester.enterText(
        find.byKey(const Key('login-username')),
        'vadym@intochat.io',
      );
      await tester.enterText(
        find.byKey(const Key('login-password')),
        'strong-password-123',
      );
      await tester.enterText(
        find.byKey(const Key('login-confirm-password')),
        'strong-password-123',
      );
      await tester.ensureVisible(find.byKey(const Key('login-submit')));
      await tester.tap(find.byKey(const Key('login-submit')));
      await tester.pumpAndSettle();

      expect(logoutCalls, 0);
      expect(
        redirectedTo?.toString(),
        'https://cloud.intochat.io/identity/external?t=test-ticket&returnUrl=%2F',
      );
    },
  );
}
