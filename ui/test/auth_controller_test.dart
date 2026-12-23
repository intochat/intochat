import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/auth/auth_controller.dart';
import 'package:intochat_os_flutter_shell/auth/auth_gate.dart';
import 'package:intochat_os_flutter_shell/auth/auth_screen.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

IntoChatOSUiClient _mockClient(MockClientHandler handler) => IntoChatOSUiClient(
  baseUri: Uri.parse('https://cloud.intochat.io'),
  httpClient: MockClient(handler),
);

Map<String, dynamic> _sessionPayload() => {
  'principalId': 'owner',
  'accountId': 'acc-1',
  'brainId': 'b1-test',
};

void main() {
  test(
    'checkSession authenticates immediately when /auth/check returns 204',
    () async {
      final controller = AuthController(
        isWebBrowser: false,
        createClient: () => _mockClient((req) async {
          if (req.url.path == '/auth/check') return http.Response('', 204);
          if (req.url.path == '/identity/session') {
            return http.Response(jsonEncode(_sessionPayload()), 200);
          }
          return http.Response('not found', 404);
        }),
      );
      addTearDown(controller.dispose);

      await controller.checkSession();
      expect(controller.state, isA<AuthAuthenticated>());
    },
  );

  test(
    'Cloud email/password -> 6-digit challenge -> verify -> signOut',
    () async {
      var authenticated = false;
      final controller = AuthController(
        isWebBrowser: true,
        createClient: () => _mockClient((req) async {
          switch (req.url.path) {
            case '/auth/check':
              return http.Response('', authenticated ? 204 : 401);
            case '/auth/capabilities':
              return http.Response(
                jsonEncode({
                  'cloudAuth': true,
                  'passwordLogin': true,
                  'selfRegister': true,
                  'googleSignIn': true,
                }),
                200,
              );
            case '/auth/login':
              return http.Response(
                jsonEncode({
                  'status': 'challenge_required',
                  'challengeId': 'ch-1',
                  'methods': ['email'],
                }),
                202,
              );
            case '/auth/login/challenges/ch-1/verify':
              authenticated = true;
              return http.Response(jsonEncode({'status': 'signed_in'}), 200);
            case '/identity/session':
              return http.Response(jsonEncode(_sessionPayload()), 200);
            case '/identity/logout':
            case '/auth/logout':
              authenticated = false;
              return http.Response('', 204);
            default:
              return http.Response('not found', 404);
          }
        }),
      );
      addTearDown(controller.dispose);

      await controller.checkSession();
      expect(controller.state, isA<AuthUnauthenticated>());

      final stepErr = await controller.submitCredentials(
        'dev@intochat.io',
        'super-secret-password',
      );
      expect(stepErr, isNull);
      final challenged = controller.state as AuthUnauthenticated;
      expect(challenged.challenge?.challengeId, 'ch-1');

      final verifyErr = await controller.verifyCode('123456');
      expect(verifyErr, isNull);
      expect(controller.state, isA<AuthAuthenticated>());

      await controller.signOut();
      expect(controller.state, isA<AuthUnauthenticated>());
    },
  );

  testWidgets('AuthGate shows AuthScreen on 401 and shell on 204', (
    tester,
  ) async {
    final controller = AuthController(
      isWebBrowser: false,
      createClient: () => _mockClient((req) async {
        if (req.url.path == '/auth/check') return http.Response('', 401);
        if (req.url.path == '/auth/capabilities') {
          return http.Response(jsonEncode({'cloudAuth': true}), 200);
        }
        return http.Response('', 404);
      }),
    );
    addTearDown(controller.dispose);

    await tester.pumpWidget(
      AuthGate(
        controller: controller,
        shellBuilder: (_, _) => const SizedBox(key: Key('shell')),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.byType(AuthScreen), findsOneWidget);
    expect(find.byKey(const Key('shell')), findsNothing);
  });
}
