import 'dart:async';
import 'dart:convert';

import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart'
    show openExternalUrl, resolveHttpOrigin;
import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/material.dart';
import 'package:flutter/semantics.dart';

import 'auth/brain_session_gate.dart';
import 'host/companion/host_tray_and_orb_controller.dart';
import 'host/console/standalone_console_app.dart';
import 'workspace/workspace_app.dart';
import 'workspace/workspace_store.dart';

// Kept for the application lifetime so the test opt-in remains active.
// ignore: unused_element
SemanticsHandle? _semantics;

Future<void> main([List<String> args = const []]) async {
  IntoChatOSHostEnv.setCliArguments(args);
  WidgetsFlutterBinding.ensureInitialized();

  // Chromeless transparent circular Ino Companion Orb window (`--into-window-kind=orb`).
  if (IntoChatOSHostEnv.cliWindowKind?.trim().toLowerCase() == 'orb') {
    runApp(const InoCompanionOrbApp());
    return;
  }

  // Frameless floating spotlight Console window (`--into-window-kind=console`).
  if (IntoChatOSHostEnv.isStandaloneConsoleWindow) {
    runApp(const StandaloneConsoleApp());
    return;
  }

  // Strip any `#presence=<token>` fragment from the address bar immediately on web
  // before reading `defaultRouteName` or building any Navigator.
  final webPresenceToken = IntoChatOSHostEnv.consumeWebPresenceToken();

  // Headless drivers (Playwright e2e) cannot read Flutter's canvas. They opt in
  // to the semantics DOM with ?semantics=true so native text locators work.
  if (kIsWeb && Uri.base.queryParameters['semantics'] == 'true') {
    _semantics = SemanticsBinding.instance.ensureSemantics();
  }

  // A containerized bundle learns the kernel URL from same-origin config.json;
  // bundles with baked defines skip the fetch inside loadServedConfig.
  await IntoChatOSHostEnv.loadServedConfig();

  final chat = IntoChatOSHostEnv.resolveChat();
  // Capture the deep link before the authentication gate builds its Navigator.
  var initialLocation = kIsWeb
      ? Uri.base
      : Uri.parse(WidgetsBinding.instance.platformDispatcher.defaultRouteName);

  // The gate owns client construction now: it must hold the credentials the
  // kernel accepted before any stream opens.
  runApp(
    BrainSessionGate(
      initialWebPresenceToken: webPresenceToken,
      builder: (client, status, switchAccount) => buildShell(
        chat: chat,
        onSwitchAccount: switchAccount,
        edge: client,
        statusMessage: status,
        initialLocation: initialLocation,
      ),
      shellWithClaimBuilder: (client, status, switchAccount, claimGuestBrain) =>
          buildShell(
            chat: chat,
            onSwitchAccount: () async {
              // Preserve a link opened after startup when the gate replaces the shell.
              if (kIsWeb && Uri.base.fragment.startsWith('/open?')) {
                initialLocation = Uri.parse(Uri.base.fragment);
              }
              await switchAccount();
            },
            onSaveGuestBrain: () {
              if (kIsWeb && Uri.base.fragment.startsWith('/open?')) {
                initialLocation = Uri.parse(Uri.base.fragment);
              }
              unawaited(claimGuestBrain());
            },
            edge: client,
            statusMessage: status,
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
          : '${resolveHttpOrigin(edge.baseUri, fallback: edge.baseUri.toString())}|${edge.workspaceIdentity}',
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
    onOpenUrl: openExternalUrl,
  );
}
