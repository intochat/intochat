import 'dart:convert';

import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/auth/brain_session_gate.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

void main() {
  testWidgets(
    'switch removes previous shell before logout and isolates the next account',
    (tester) async {
      var principal = 'alice';
      var removed = false;
      await tester.pumpWidget(
        BrainSessionGate(
          createClient: (_) => IntoChatOSUiClient(
            baseUri: Uri.parse('http://kernel'),
            httpClient: MockClient((request) async {
              switch (request.url.path) {
                case '/auth/check':
                  return http.Response('', 204);
                case '/identity/logout':
                  expect(removed, isTrue);
                  return http.Response('', 204);
                case '/identity/login':
                  principal = jsonDecode(request.body)['principalId'] as String;
                case '/identity/session':
                  break;
                default:
                  return http.Response('', 404);
              }
              return http.Response(
                jsonEncode({
                  'principalId': principal,
                  'accountId': '$principal-account',
                  'brainId': '$principal-home',
                }),
                200,
              );
            }),
          ),
          builder: (client, status, switchAccount) => MaterialApp(
            home: _SessionShell(
              key: ValueKey(client!.workspaceIdentity),
              onDispose: () => removed = true,
              child: Column(
                children: [
                  Text(client.workspaceIdentity),
                  TextButton(
                    onPressed: switchAccount,
                    child: const Text('Switch account'),
                  ),
                ],
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('alice|alice-account'), findsOneWidget);
      await tester.tap(find.text('Switch account'));
      await tester.pumpAndSettle();
      expect(find.text('alice|alice-account'), findsNothing);
      await tester.enterText(find.byKey(const Key('login-username')), 'bob');
      await tester.enterText(
        find.byKey(const Key('login-password')),
        'bob-password-123',
      );
      await tester.tap(find.byKey(const Key('login-submit')));
      await tester.pumpAndSettle();
      expect(find.text('bob|bob-account'), findsOneWidget);
      expect(find.text('alice|alice-account'), findsNothing);
    },
  );

  testWidgets(
    'non-loopback kernel gates Google sign-in and self-registration via /auth/capabilities',
    (tester) async {
      await tester.pumpWidget(
        BrainSessionGate(
          isWebBrowser: true,
          readLocalAccount: (_) async => null,
          createClient: (_) => IntoChatOSUiClient(
            baseUri: Uri.parse('https://cloud.intochat.io'),
            httpClient: MockClient((request) async {
              if (request.url.path == '/auth/check') {
                return http.Response('', 401);
              }
              if (request.url.path == '/auth/capabilities') {
                return http.Response(
                  jsonEncode({
                    'passwordLogin': true,
                    'selfRegister': false,
                    'googleSignIn': true,
                    'basicBootstrap': false,
                  }),
                  200,
                );
              }
              return http.Response('', 404);
            }),
          ),
          builder: (_, _, _) => const SizedBox.shrink(),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('Log in to IntoChat'), findsOneWidget);
      expect(find.text('Continue with Google'), findsOneWidget);
      expect(find.text('Create account'), findsNothing);
    },
  );

  testWidgets(
    'hides Google sign-in when googleSignIn capability is false or on desktop',
    (tester) async {
      await tester.pumpWidget(
        BrainSessionGate(
          isWebBrowser: true,
          readLocalAccount: (_) async => null,
          createClient: (_) => IntoChatOSUiClient(
            baseUri: Uri.parse('http://localhost:5000'),
            httpClient: MockClient((request) async {
              if (request.url.path == '/auth/check') {
                return http.Response('', 401);
              }
              if (request.url.path == '/auth/capabilities') {
                return http.Response(
                  jsonEncode({
                    'passwordLogin': true,
                    'selfRegister': true,
                    'googleSignIn': false,
                    'basicBootstrap': false,
                  }),
                  200,
                );
              }
              return http.Response('', 404);
            }),
          ),
          builder: (_, _, _) => const SizedBox.shrink(),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('Log in to IntoChat'), findsOneWidget);
      expect(find.text('Continue with Google'), findsNothing);
      expect(find.text('Create account'), findsOneWidget);
    },
  );

  testWidgets(
    'basicBootstrap fallback hydrates session in one readSession request',
    (tester) async {
      var sessionReads = 0;
      IntoChatOSUiClient? activeClient;
      await tester.pumpWidget(
        BrainSessionGate(
          readLocalAccount: (_) async => null,
          createClient: (credentials) => IntoChatOSUiClient(
            baseUri: Uri.parse('https://os.example'),
            credentials: credentials,
            httpClient: MockClient((request) async {
              switch (request.url.path) {
                case '/auth/check':
                  return http.Response('', 401);
                case '/auth/capabilities':
                  return http.Response(
                    jsonEncode({
                      'passwordLogin': true,
                      'selfRegister': false,
                      'googleSignIn': false,
                      'basicBootstrap': true,
                    }),
                    200,
                  );
                case '/identity/login':
                  return http.Response('', 401);
                case '/identity/session':
                  sessionReads++;
                  if (request.headers['authorization'] ==
                      'Basic ${base64Encode(utf8.encode('ops:secret-123456'))}') {
                    return http.Response(
                      jsonEncode({
                        'principalId': 'ops',
                        'accountId': 'ops',
                        'brainId': 'owner',
                      }),
                      200,
                    );
                  }
                  return http.Response('', 401);
                default:
                  return http.Response('', 404);
              }
            }),
          ),
          builder: (client, _, _) {
            activeClient = client;
            return MaterialApp(
              home: Scaffold(body: Text(client!.defaultBrainId!)),
            );
          },
        ),
      );
      await tester.pumpAndSettle();
      await tester.enterText(find.byKey(const Key('login-username')), 'ops');
      await tester.enterText(
        find.byKey(const Key('login-password')),
        'secret-123456',
      );
      await tester.tap(find.byKey(const Key('login-submit')));
      await tester.pumpAndSettle();
      expect(sessionReads, 1);
      expect(activeClient?.principalId, 'ops');
      expect(activeClient?.defaultBrainId, 'owner');
    },
  );
}

class _SessionShell extends StatefulWidget {
  const _SessionShell({
    super.key,
    required this.child,
    required this.onDispose,
  });
  final Widget child;
  final VoidCallback onDispose;
  @override
  State<_SessionShell> createState() => _SessionShellState();
}

class _SessionShellState extends State<_SessionShell> {
  @override
  void dispose() {
    widget.onDispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(body: widget.child);
}
