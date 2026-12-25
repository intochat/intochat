import 'dart:async';
import 'dart:convert';

import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/material.dart';
import 'package:flutter/semantics.dart';
import 'package:url_launcher/url_launcher.dart' as url_launcher;

import 'auth/auth_gate.dart';
import 'workspace/workspace_app.dart';
import 'workspace/workspace_store.dart';

final List<SemanticsHandle> _retainedSemantics = [];

Future<void> main([List<String> args = const []]) async {
  IntoChatOSHostEnv.setCliArguments(args);
  WidgetsFlutterBinding.ensureInitialized();

  if (kIsWeb && Uri.base.queryParameters['semantics'] == 'true') {
    _retainedSemantics.add(SemanticsBinding.instance.ensureSemantics());
  }

  await IntoChatOSHostEnv.loadServedConfig();

  final chat = IntoChatOSHostEnv.resolveChat();
  var initialLocation = kIsWeb
      ? Uri.base
      : Uri.parse(WidgetsBinding.instance.platformDispatcher.defaultRouteName);

  runApp(
    AuthGate(
      shellBuilder: (client, signOut) => buildShell(
        chat: chat,
        onSwitchAccount: () async {
          if (kIsWeb && Uri.base.fragment.startsWith('/open?')) {
            initialLocation = Uri.parse(Uri.base.fragment);
          }
          await signOut();
        },
        edge: client,
        initialLocation: initialLocation,
      ),
    ),
  );
}

@visibleForTesting
Widget buildShell({
  required String chat,
  required IntoChatOSUiClient? edge,
  String? statusMessage,
  WorkspaceStore? workspaceStore,
  Uri? initialLocation,
  Future<void> Function()? onSwitchAccount,
  VoidCallback? onSaveGuestBrain,
}) {
  final scope = base64Url.encode(
    utf8.encode(
      edge == null
          ? 'offline'
          : '${edge.baseUri.hasAuthority ? '${edge.baseUri.scheme}://${edge.baseUri.authority}' : edge.baseUri}|${edge.workspaceIdentity}',
    ),
  );
  return WorkspaceApp(
    key: ValueKey(scope),
    onSwitchAccount: onSwitchAccount,
    onSaveGuestBrain: onSaveGuestBrain,
    persistenceKey: 'intochatos.preferences.v1.$scope',
    store: workspaceStore,
    initialLocation: initialLocation,
    kernelBaseUri: edge?.baseUri,
    programmingClient: edge,
    statusMessage: statusMessage,
    onOpenUrl: (uri) => url_launcher.launchUrl(
      uri,
      mode: url_launcher.LaunchMode.externalApplication,
    ),
  );
}
