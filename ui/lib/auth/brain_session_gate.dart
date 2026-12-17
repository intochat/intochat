import 'dart:async';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:url_launcher/url_launcher.dart';

import '../onboarding/warm_paper_onboarding.dart';
import 'credential_store.dart' as store;
import 'login_screen.dart';
import 'local_account.dart';
import 'local_account_io.dart'
    if (dart.library.js_interop) 'local_account_web.dart'
    as local;

/// Builds the signed-in shell once a client is available.
typedef ShellBuilder = Widget Function(
  IntoChatOSUiClient? client,
  String? statusMessage,
  Future<void> Function() switchAccount,
);

/// Creates a client for the given credentials, or throws if the kernel
/// location cannot be resolved.
typedef ClientFactory = IntoChatOSUiClient Function(
  BasicCredentials? credentials,
);

IntoChatOSUiClient _fromEnvironment(BasicCredentials? credentials) =>
    IntoChatOSUiClient.fromEnvironment(credentials: credentials);

// Verify the session before opening a workspace; connection failures remain retryable.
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
  final bool showOnboarding;
  final ValueChanged<OnboardingResult>? onOnboardingComplete;

  @override
  State<BrainSessionGate> createState() => _BrainSessionGateState();
}

enum _Phase {
  probing,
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

  @override
  void initState() {
    super.initState();
    _pendingWebPresenceToken =
        widget.initialWebPresenceToken ?? widget.consumeWebPresenceToken();
    final stored = store.readStoredCredentials();
    _lastUsername = stored?.username ?? '';
    unawaited(_attempt(stored, fromStartup: true));
  }

  /// Returns an error message when the credentials were rejected, else null.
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
          // Invalid or expired fragment proof: clear it and proceed to normal session check.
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

  void _enterShell(IntoChatOSUiClient? client, String? statusMessage) {
    if (!mounted) {
      client?.close();
      return;
    }
    if (!identical(_preservedGuestClient, client)) {
      _preservedGuestClient?.close();
    }
    _preservedGuestClient = null;
    setState(() {
      _claimingGuestBrain = false;
      _pendingCloudChallenge = null;
      _phase = (widget.showOnboarding && !_onboardingCompleted)
          ? _Phase.onboarding
          : _Phase.ready;
      _client = client;
      _statusMessage = statusMessage;
    });
  }

  String _currentReturnUrl() {
    if (!widget.isWebBrowser) return '/';
    final path = Uri.base.path.isEmpty ? '/' : Uri.base.path;
    final query = Uri.base.hasQuery ? '?${Uri.base.query}' : '';
    final candidate = '$path$query';
    return candidate.startsWith('/auth/') ? '/' : candidate;
  }

  Future<void> _followRedirect(Uri target) async {
    if (widget.openRedirectUrl != null) {
      await widget.openRedirectUrl!(target);
      return;
    }
    if (IntoChatOSHostEnv.isSovereignBareMetal()) {
      await Clipboard.setData(ClipboardData(text: target.toString()));
      return;
    }
    await launchUrl(target, webOnlyWindowName: '_self');
  }

  void _signInWithGoogle() {
    final client = widget.createClient(null);
    final returnUrl = Uri.encodeQueryComponent(_currentReturnUrl());
    final target = client.baseUri.resolve(
      '/auth/google/start?returnUrl=$returnUrl',
    );
    client.close();
    unawaited(_followRedirect(target));
  }

  Future<String?> _completeCloudStep(
    IntoChatOSUiClient client,
    CloudAuthStepResult step,
  ) async {
    if (!step.signedIn) {
      client.close();
      if (mounted) {
        setState(() {
          _pendingCloudChallenge = step;
          _loginError = null;
        });
      }
      return null;
    }
    final redirect = step.redirectUrl;
    if (redirect != null && redirect.isNotEmpty) {
      final resolved = client.baseUri.resolve(redirect);
      client.close();
      await _followRedirect(resolved);
      return null;
    }
    await client.readSession();
    store.clearStoredCredentials();
    _enterShell(client, null);
    return null;
  }

  Future<String?> _verifyCloudCode(String code) async {
    final challenge = _pendingCloudChallenge;
    if (challenge == null || challenge.challengeId == null) {
      return 'Verification session expired. Please sign in again.';
    }
    final client = widget.createClient(null);
    try {
      final method = challenge.methods.contains('email')
          ? 'email'
          : challenge.methods.first;
      final step = await client.verifyCloudAuthCode(
        challengeId: challenge.challengeId!,
        code: code,
        isSignUpCode: challenge.isSignUpCode,
        method: method,
        returnUrl: _currentReturnUrl(),
      );
      return await _completeCloudStep(client, step);
    } on UiRequestException catch (error) {
      client.close();
      if (error.statusCode == 429) {
        return 'Too many attempts. Wait a moment and try again.';
      }
      return 'Invalid or expired verification code.';
    } on Object {
      client.close();
      return 'Unable to verify code. Please try again.';
    }
  }

  Future<String?> _signIn(
    String username,
    String password, {
    bool register = false,
  }) async {
    _lastUsername = username;
    final client = widget.createClient(null);
    if (_caps.cloudAuth) {
      try {
        final step = await client.beginCloudAuth(
          username,
          password,
          register: register,
          returnUrl: _currentReturnUrl(),
        );
        return await _completeCloudStep(client, step);
      } on UiRequestException catch (error) {
        client.close();
        if (error.statusCode == 409) {
          return 'An account with this email already exists. Sign in instead.';
        }
        if (error.statusCode == 423) {
          return 'Too many failed attempts. Please wait 15 minutes and try again.';
        }
        if (error.statusCode == 429) {
          return 'Too many requests. Please wait a moment and try again.';
        }
        return register
            ? 'Account creation failed. Use a valid email and a password of at least 12 characters.'
            : 'Sign in failed. Check your email and password.';
      } on Object {
        client.close();
        return 'Unable to connect. Please try again.';
      }
    }
    try {
      await client.signIn(username, password, register: register);
      store.clearStoredCredentials();
      _enterShell(client, null);
      return null;
    } on Object {
      client.close();
      if (!register && _caps.basicBootstrap) {
        // The bootstrap administrator can use the configured Basic credential;
        // readSession() validates and hydrates principalId/accountId/defaultBrainId in 1 request.
        final creds = BasicCredentials(username: username, password: password);
        final basic = widget.createClient(creds);
        try {
          await basic.readSession();
          if (basic.principalId != null &&
              basic.accountId != null &&
              basic.defaultBrainId != null &&
              basic.principalId == username) {
            store.writeStoredCredentials(creds);
            _enterShell(basic, null);
            return null;
          }
        } on Object {
          /* Show the same authentication error. */
        }
        basic.close();
      }
      return register
          ? 'Account creation failed. Use a unique lowercase username and a password of at least 12 characters.'
          : 'Sign in failed. Check the username and password.';
    }
  }

  /// Opens the account creation / Google sign-in screen WITHOUT calling
  /// `POST /identity/logout`, keeping the active `try-*` guest session cookie
  /// intact so `/identity/external`, `/identity/login`, or `/identity/register`
  /// claims and promotes the Day-0 ephemeral brain in-place via `BrainClaimService`.
  Future<void> _claimGuestBrain() async {
    final activeGuest = _client;
    AuthCapabilities caps = _caps;
    if (activeGuest != null) {
      caps = await activeGuest.readAuthCapabilities();
    }
    if (!mounted) return;
    setState(() {
      _preservedGuestClient = activeGuest;
      _client = null;
      _caps = caps;
      _claimingGuestBrain = true;
      _pendingCloudChallenge = null;
      _phase = _Phase.login;
      _loginError = null;
    });
  }

  void _cancelClaimGuestBrain() {
    final guest = _preservedGuestClient;
    if (guest == null || !mounted) return;
    setState(() {
      _client = guest;
      _preservedGuestClient = null;
      _claimingGuestBrain = false;
      _pendingCloudChallenge = null;
      _phase = _Phase.ready;
      _loginError = null;
    });
  }

  Future<void> _switchAccount() async {
    final previous = _client ?? _preservedGuestClient;
    _preservedGuestClient = null;
    setState(() {
      _claimingGuestBrain = false;
      _pendingCloudChallenge = null;
      _phase = _Phase.probing;
      _client = null;
    });
    // Remove the shell and cancel its subscriptions before replacing the cookie.
    await WidgetsBinding.instance.endOfFrame;
    try {
      await previous?.signOut();
      store.clearStoredCredentials();
      final caps = previous != null
          ? await previous.readAuthCapabilities()
          : _caps;
      previous?.close();
      if (mounted) {
        setState(() {
          _caps = caps;
          _phase = _Phase.login;
          _loginError = null;
        });
      }
    } on Object {
      if (mounted) {
        setState(() {
          _phase = _Phase.logoutFailed;
          _client = previous;
        });
      }
    }
  }

  @override
  void dispose() {
    _client?.close();
    _preservedGuestClient?.close();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (_phase == _Phase.onboarding) {
      return MaterialApp(
        title: 'IntoChat',
        debugShowCheckedModeBanner: false,
        theme: UiTheme.light('intochat'),
        home: WarmPaperOnboardingFlow(
          onComplete: (result) {
            widget.onOnboardingComplete?.call(result);
            if (!mounted) return;
            setState(() {
              _onboardingCompleted = true;
              _phase = _Phase.ready;
            });
          },
          onSkipAll: () {
            if (!mounted) return;
            setState(() {
              _onboardingCompleted = true;
              _phase = _Phase.ready;
            });
          },
        ),
      );
    }

    if (_phase == _Phase.ready) {
      if (widget.shellWithClaimBuilder != null) {
        return widget.shellWithClaimBuilder!(
          _client,
          _statusMessage,
          _switchAccount,
          _claimGuestBrain,
        );
      }
      return widget.builder(_client, _statusMessage, _switchAccount);
    }

    return MaterialApp(
      title: 'IntoChat',
      debugShowCheckedModeBanner: false,
      // v2 is the default for everyone and the gate runs before user
      // settings load, so it always uses the IntoChat theme.
      theme: UiTheme.light('intochat'),
      darkTheme: UiTheme.dark('intochat'),
      themeMode: UiTheme.modeFor('intochat'),
      home: _phase == _Phase.localFailed || _phase == _Phase.connectionFailed
          ? Builder(
              builder: (ctx) {
                final c = UiColors.of(ctx);
                final message = _phase == _Phase.localFailed
                    ? 'Could not open your local account.'
                    : 'Unable to connect to your account.';
                return Scaffold(
                  backgroundColor: c.surfacePage,
                  body: SafeArea(
                    child: Center(
                      child: SingleChildScrollView(
                        padding: const EdgeInsets.all(24),
                        child: ConstrainedBox(
                          constraints: const BoxConstraints(maxWidth: 520),
                          child: Column(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              SvgPicture.asset(
                                'assets/illustrations/error_boundary_calm.svg',
                                width: 168,
                                height: 112,
                                semanticsLabel:
                                    'Connection paused illustration',
                              ),
                              const SizedBox(height: 16),
                              UiErrorBoundaryCard(
                                title: _phase == _Phase.localFailed
                                    ? 'Local account unavailable'
                                    : 'Brain connection paused',
                                message: message,
                                retryLabel: 'Retry',
                                onRetry: () {
                                  setState(() => _phase = _Phase.probing);
                                  unawaited(
                                    _attempt(
                                      store.readStoredCredentials(),
                                      fromStartup: true,
                                    ),
                                  );
                                },
                              ),
                            ],
                          ),
                        ),
                      ),
                    ),
                  ),
                );
              },
            )
          : _phase == _Phase.logoutFailed
          ? Builder(
              builder: (ctx) {
                final c = UiColors.of(ctx);
                return Scaffold(
                  backgroundColor: c.surfacePage,
                  body: SafeArea(
                    child: Center(
                      child: SingleChildScrollView(
                        padding: const EdgeInsets.all(24),
                        child: ConstrainedBox(
                          constraints: const BoxConstraints(maxWidth: 520),
                          child: UiErrorBoundaryCard(
                            title: 'Sign-out incomplete',
                            message: 'Could not end the session.',
                            retryLabel: 'Retry sign out',
                            onRetry: _switchAccount,
                          ),
                        ),
                      ),
                    ),
                  ),
                );
              },
            )
          : _phase == _Phase.login
          ? LoginScreen(
              onSubmit: _signIn,
              onRegister: _caps.selfRegister
                  ? (username, password) =>
                        _signIn(username, password, register: true)
                  : null,
              onGoogleSignIn: widget.isWebBrowser && _caps.googleSignIn
                  ? _signInWithGoogle
                  : null,
              onCancel: _claimingGuestBrain && _preservedGuestClient != null
                  ? _cancelClaimGuestBrain
                  : null,
              emailMode: _caps.cloudAuth,
              initialRegister: _claimingGuestBrain && _caps.selfRegister,
              claimingGuestBrain: _claimingGuestBrain,
              pendingChallengeLabel: _pendingCloudChallenge == null
                  ? null
                  : 'Enter the 6-digit verification code sent to $_lastUsername.',
              onVerifyCode: _pendingCloudChallenge != null
                  ? _verifyCloudCode
                  : null,
              onDismissChallenge: _pendingCloudChallenge != null
                  ? () => setState(() {
                      _pendingCloudChallenge = null;
                      _loginError = null;
                    })
                  : null,
              initialUsername: _lastUsername,
              errorMessage: _loginError,
            )
          : Builder(
              builder: (ctx) {
                final c = UiColors.of(ctx);
                return Scaffold(
                  backgroundColor: c.surfacePage,
                  body: Center(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        const UiLottie(
                          asset: 'assets/lottie/loading_orbit.json',
                          width: 64,
                          height: 64,
                          fallbackIcon: 'sparkles',
                          semanticsLabel: 'Connecting to IntoChat Brain',
                        ),
                        const SizedBox(height: 12),
                        Text(
                          'Connecting to your brain…',
                          style: UiType.textStyle(
                            13.5,
                            weight: FontWeight.w500,
                            color: c.textMuted,
                          ),
                        ),
                      ],
                    ),
                  ),
                );
              },
            ),
    );
  }
}
