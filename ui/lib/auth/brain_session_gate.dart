import 'dart:async';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:url_launcher/url_launcher.dart';

import '../onboarding/warm_paper_onboarding.dart';
import 'brain_connection_setup_screen.dart';
import 'credential_store.dart' as store;
import 'login_screen.dart';
import 'local_account.dart';
import 'local_account_io.dart'
    if (dart.library.js_interop) 'local_account_web.dart'
    as local;

part 'brain_session_gate_actions.dart';
part 'brain_session_gate_view.dart';

typedef ShellBuilder = Widget Function(
  IntoChatOSUiClient? client,
  String? statusMessage,
  Future<void> Function() switchAccount,
);

typedef ClientFactory = IntoChatOSUiClient Function(
  BasicCredentials? credentials,
);

IntoChatOSUiClient _fromEnvironment(BasicCredentials? credentials) =>
    IntoChatOSUiClient.fromEnvironment(credentials: credentials);

final class BrainSessionGate extends StatefulWidget {
  const BrainSessionGate({
    super.key,
    required this.builder,
    this.shellWithClaimBuilder,
    this.createClient = _fromEnvironment,
    this.readLocalAccount = local.readLocalAccount,
    this.initialWebPresenceToken,
    this.consumeWebPresenceToken = IntoChatOSHostEnv.consumeWebPresenceToken,
    this.isWebBrowser = kIsWeb,
    this.openRedirectUrl,
    this.scanLanPeers = scanLanMeshBeacons,
    this.showOnboarding = false,
    this.onOnboardingComplete,
  });

  final ShellBuilder builder;
  final Widget Function(
    IntoChatOSUiClient? client,
    String? statusMessage,
    Future<void> Function() switchAccount,
    Future<void> Function() claimGuestBrain,
  )?
  shellWithClaimBuilder;
  final ClientFactory createClient;
  final Future<LocalAccount?> Function(Uri) readLocalAccount;
  final String? initialWebPresenceToken;
  final String? Function() consumeWebPresenceToken;
  final bool isWebBrowser;
  final Future<void> Function(Uri url)? openRedirectUrl;
  final LanScannerCallback scanLanPeers;
  final bool showOnboarding;
  final ValueChanged<OnboardingResult>? onOnboardingComplete;

  bool get usesDefaultEnvironmentFactory =>
      identical(createClient, _fromEnvironment);

  @override
  State<BrainSessionGate> createState() => _BrainSessionGateState();
}

enum _Phase {
  probing,
  configureTarget,
  login,
  onboarding,
  ready,
  logoutFailed,
  localFailed,
  connectionFailed,
}

final class _BrainSessionGateState extends State<BrainSessionGate> {
  _Phase _phase = _Phase.probing;
  IntoChatOSUiClient? _client;
  IntoChatOSUiClient? _preservedGuestClient;
  String? _statusMessage;
  String? _loginError;
  String _lastUsername = '';
  String? _pendingWebPresenceToken;
  AuthCapabilities _caps = const AuthCapabilities();
  bool _claimingGuestBrain = false;
  bool _onboardingCompleted = false;
  CloudAuthStepResult? _pendingCloudChallenge;
  _Phase? _phaseBeforeTargetSetup;

  @override
  void initState() {
    super.initState();
    _pendingWebPresenceToken =
        widget.initialWebPresenceToken ?? widget.consumeWebPresenceToken();
    final stored = store.readStoredCredentials();
    _lastUsername = stored?.username ?? '';
    if (widget.usesDefaultEnvironmentFactory &&
        !widget.isWebBrowser &&
        !IntoChatOSHostEnv.hasConfiguredUiBase()) {
      _phase = _Phase.configureTarget;
      return;
    }
    unawaited(_attempt(stored, fromStartup: true));
  }

  Future<String?> _attempt(
    BasicCredentials? credentials, {
    bool fromStartup = false,
  }) async {
    final IntoChatOSUiClient client;
    try {
      client = widget.createClient(credentials);
    } on Object {
      if (mounted) setState(() => _phase = _Phase.connectionFailed);
      return 'Unable to connect to your account.';
    }
    if (fromStartup) {
      final presenceToken = _pendingWebPresenceToken;
      if (presenceToken != null && presenceToken.isNotEmpty) {
        try {
          await client.exchangeLocalPresence(presenceToken);
          _pendingWebPresenceToken = null;
        } on UiRequestException {
          _pendingWebPresenceToken = null;
        } on Object {
          client.close();
          if (mounted) setState(() => _phase = _Phase.connectionFailed);
          return 'Unable to connect to your account.';
        }
      }
    }
    if (fromStartup && credentials == null) {
      try {
        final account = await widget.readLocalAccount(client.baseUri);
        if (account != null) {
          await client.signInLocalAccount(
            account.principalId,
            account.password,
          );
          _enterShell(client, null);
          return null;
        }
      } on Object {
        client.close();
        if (mounted) setState(() => _phase = _Phase.localFailed);
        return 'Could not open your local account.';
      }
    }

    bool accepted;
    try {
      accepted = await client.checkAuth();
    } on Object {
      client.close();
      if (mounted) setState(() => _phase = _Phase.connectionFailed);
      return 'Unable to connect to your account.';
    }
    if (!accepted) {
      final caps = await client.readAuthCapabilities();
      client.close();
      if (credentials != null) {
        store.clearStoredCredentials();
      }
      if (mounted) {
        final authError = fromStartup
            ? Uri.base.queryParameters['auth_error']
            : null;
        final googleFailed = authError == 'google';
        final inviteOnly = authError == 'invite_only';
        final stepUpChallengeId = fromStartup
            ? Uri.base.queryParameters['challengeId']?.trim()
            : null;
        setState(() {
          _caps = caps;
          _phase = _Phase.login;
          if (stepUpChallengeId != null && stepUpChallengeId.isNotEmpty) {
            _pendingCloudChallenge = CloudAuthStepResult.challenge(
              challengeId: stepUpChallengeId,
              methods: const ['authenticator', 'recovery'],
              isSignUpCode: false,
            );
            _loginError = null;
          } else {
            _loginError = inviteOnly
                ? 'IntoChat Cloud is invite-only. Email vlad@intochat.io to request access, or run IntoChat locally.'
                : googleFailed
                ? 'Google sign-in failed. Please try again.'
                : fromStartup && credentials == null
                ? null
                : 'Sign in failed. Check the username and password.';
          }
        });
      }
      return 'Sign in failed. Check the username and password.';
    }

    try {
      await client.readSession();
      if (client.principalId == null ||
          client.accountId == null ||
          client.defaultBrainId == null) {
        final caps = await client.readAuthCapabilities();
        client.close();
        if (mounted) {
          setState(() {
            _caps = caps;
            _phase = _Phase.login;
          });
        }
        return null;
      }
    } on Object {
      final caps = await client.readAuthCapabilities();
      client.close();
      if (mounted) {
        setState(() {
          _caps = caps;
          _phase = _Phase.login;
          _loginError = 'Could not load your account. Please sign in again.';
        });
      }
      return 'Could not load your account. Please sign in again.';
    }
    if (credentials != null) {
      store.writeStoredCredentials(credentials);
    }
    _enterShell(client, null);
    return null;
  }

  void _update(VoidCallback fn) => setState(fn);

  @override
  void dispose() {
    _client?.close();
    _preservedGuestClient?.close();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => _buildGate(context);
}
