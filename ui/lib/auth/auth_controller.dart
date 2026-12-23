import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:url_launcher/url_launcher.dart';

typedef AuthClientFactory = IntoChatOSUiClient Function();

sealed class AuthState {
  const AuthState();
}

final class AuthLoading extends AuthState {
  const AuthLoading();
}

final class AuthUnauthenticated extends AuthState {
  const AuthUnauthenticated({
    required this.capabilities,
    this.email = '',
    this.challenge,
    this.error,
  });

  final AuthCapabilities capabilities;
  final String email;
  final CloudAuthStepResult? challenge;
  final String? error;
}

final class AuthUnavailable extends AuthState {
  const AuthUnavailable(this.message);

  final String message;
}

final class AuthAuthenticated extends AuthState {
  const AuthAuthenticated(this.client);

  final IntoChatOSUiClient client;
}

final class AuthController extends ChangeNotifier {
  AuthController({
    AuthClientFactory? createClient,
    this.isWebBrowser = kIsWeb,
    this.openRedirectUrl,
  }) : createClient = createClient ?? IntoChatOSUiClient.fromEnvironment;

  final AuthClientFactory createClient;
  final bool isWebBrowser;
  final Future<void> Function(Uri url)? openRedirectUrl;

  AuthState _state = const AuthLoading();
  AuthState get state => _state;

  IntoChatOSUiClient? _activeClient;
  bool _disposed = false;

  Future<void> checkSession() async {
    _setState(const AuthLoading());
    final client = createClient();
    try {
      if (await client.checkAuth()) {
        await client.readSession();
        if (client.principalId != null &&
            client.accountId != null &&
            client.defaultBrainId != null) {
          _replaceClient(client);
          _setState(AuthAuthenticated(client));
          return;
        }
      }
      final caps = await client.readAuthCapabilities();
      client.close();
      _setState(_initialUnauthenticated(caps));
    } on Object {
      client.close();
      _setState(const AuthUnavailable('Unable to connect to IntoChat.'));
    }
  }

  Future<String?> submitCredentials(
    String identifier,
    String password, {
    bool register = false,
  }) async {
    final current = _state;
    if (current is! AuthUnauthenticated) return null;

    final client = createClient();
    if (current.capabilities.cloudAuth) {
      try {
        final step = await client.beginCloudAuth(
          identifier,
          password,
          register: register,
          returnUrl: _returnUrl(),
        );
        return await _handleCloudStep(client, current, identifier, step);
      } on UiRequestException catch (e) {
        client.close();
        return e.body.isNotEmpty
            ? e.body
            : 'Authentication failed (${e.statusCode}).';
      } on Object {
        client.close();
        return 'Unable to connect. Please try again.';
      }
    }

    try {
      await client.signIn(identifier, password, register: register);
      _replaceClient(client);
      _setState(AuthAuthenticated(client));
      return null;
    } on UiRequestException catch (e) {
      client.close();
      return e.body.isNotEmpty
          ? e.body
          : 'Sign in failed (${e.statusCode}).';
    } on Object {
      client.close();
      return register
          ? 'Account creation failed. Check your credentials and try again.'
          : 'Sign in failed. Check your credentials and try again.';
    }
  }

  Future<String?> verifyCode(String code) async {
    final current = _state;
    if (current is! AuthUnauthenticated ||
        current.challenge?.challengeId == null) {
      return 'Verification session expired. Please sign in again.';
    }
    final challenge = current.challenge!;
    final client = createClient();
    try {
      final method = challenge.methods.contains('email')
          ? 'email'
          : challenge.methods.first;
      final step = await client.verifyCloudAuthCode(
        challengeId: challenge.challengeId!,
        code: code,
        isSignUpCode: challenge.isSignUpCode,
        method: method,
        returnUrl: _returnUrl(),
      );
      return await _handleCloudStep(client, current, current.email, step);
    } on UiRequestException catch (e) {
      client.close();
      return e.body.isNotEmpty
          ? e.body
          : 'Invalid or expired verification code.';
    } on Object {
      client.close();
      return 'Unable to verify code. Please try again.';
    }
  }

  void dismissChallenge() {
    final current = _state;
    if (current is! AuthUnauthenticated) return;
    _setState(
      AuthUnauthenticated(
        capabilities: current.capabilities,
        email: current.email,
      ),
    );
  }

  Future<void> signInWithGoogle() async {
    final client = createClient();
    final returnUrl = Uri.encodeQueryComponent(_returnUrl());
    final target = client.baseUri.resolve(
      '/auth/google/start?returnUrl=$returnUrl',
    );
    client.close();
    await _followRedirect(target);
  }

  Future<void> signOut() async {
    final previous = _activeClient;
    _activeClient = null;
    _setState(const AuthLoading());
    try {
      await previous?.signOut();
      final caps = previous != null
          ? await previous.readAuthCapabilities()
          : const AuthCapabilities();
      previous?.close();
      _setState(AuthUnauthenticated(capabilities: caps));
    } on Object {
      _activeClient = previous;
      _setState(const AuthUnavailable('Could not end the session.'));
    }
  }

  AuthUnauthenticated _initialUnauthenticated(AuthCapabilities caps) {
    final challengeId = isWebBrowser
        ? Uri.base.queryParameters['challengeId']?.trim()
        : null;
    if (challengeId != null && challengeId.isNotEmpty) {
      return AuthUnauthenticated(
        capabilities: caps,
        challenge: CloudAuthStepResult.challenge(
          challengeId: challengeId,
          methods: const ['authenticator', 'recovery'],
          isSignUpCode: false,
        ),
      );
    }
    final authError = isWebBrowser ? Uri.base.queryParameters['auth_error'] : null;
    final error = switch (authError) {
      'google' => 'Google sign-in failed. Please try again.',
      'invite_only' => 'Cloud access is currently invite-only.',
      _ => null,
    };
    return AuthUnauthenticated(capabilities: caps, error: error);
  }

  Future<String?> _handleCloudStep(
    IntoChatOSUiClient client,
    AuthUnauthenticated current,
    String email,
    CloudAuthStepResult step,
  ) async {
    if (!step.signedIn) {
      client.close();
      _setState(
        AuthUnauthenticated(
          capabilities: current.capabilities,
          email: email,
          challenge: step,
        ),
      );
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
    _replaceClient(client);
    _setState(AuthAuthenticated(client));
    return null;
  }

  String _returnUrl() {
    if (!isWebBrowser) return 'intochat://auth/callback';
    final path = Uri.base.path.isEmpty ? '/' : Uri.base.path;
    final query = Uri.base.hasQuery ? '?${Uri.base.query}' : '';
    final candidate = '$path$query';
    return candidate.startsWith('/auth/') ? '/' : candidate;
  }

  Future<void> _followRedirect(Uri target) async {
    if (openRedirectUrl != null) {
      await openRedirectUrl!(target);
      return;
    }
    await launchUrl(target, webOnlyWindowName: '_self');
  }

  void _replaceClient(IntoChatOSUiClient next) {
    if (!identical(_activeClient, next)) _activeClient?.close();
    _activeClient = next;
  }

  void _setState(AuthState next) {
    if (_disposed) return;
    _state = next;
    notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    _activeClient?.close();
    _activeClient = null;
    super.dispose();
  }
}
