part of 'brain_session_gate.dart';

extension _BrainSessionGateActions on _BrainSessionGateState {
  void _enterShell(IntoChatOSUiClient? client, String? statusMessage) {
    if (!mounted) {
      client?.close();
      return;
    }
    if (!identical(_preservedGuestClient, client)) {
      _preservedGuestClient?.close();
    }
    _preservedGuestClient = null;
    _update(() {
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
    if (!widget.isWebBrowser) return 'intochat://auth/callback';
    final path = Uri.base.path.isEmpty ? '/' : Uri.base.path;
    final query = Uri.base.hasQuery ? '?${Uri.base.query}' : '';
    final candidate = '$path$query';
    return candidate.startsWith('/auth/') ? '/' : candidate;
  }

  void _openTargetSetup() {
    _update(() {
      _phaseBeforeTargetSetup = _phase;
      _phase = _Phase.configureTarget;
    });
  }

  void _cancelTargetSetup() {
    final prev = _phaseBeforeTargetSetup;
    if (prev == null) return;
    _update(() {
      _phaseBeforeTargetSetup = null;
      _phase = prev;
    });
  }

  void _selectBrainTarget(Uri targetUri, {SovereignPeerInvite? invite}) {
    IntoChatOSHostEnv.rememberUiBase(targetUri.toString());
    store.clearStoredCredentials();
    _update(() {
      _phaseBeforeTargetSetup = null;
      _pendingCloudChallenge = null;
      _loginError = null;
      _phase = _Phase.probing;
    });
    unawaited(_attempt(null, fromStartup: true));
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
        _update(() {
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
          assert(true);
        }
        basic.close();
      }
      return register
          ? 'Account creation failed. Use a unique lowercase username and a password of at least 12 characters.'
          : 'Sign in failed. Check the username and password.';
    }
  }

  Future<void> _claimGuestBrain() async {
    final activeGuest = _client;
    AuthCapabilities caps = _caps;
    if (activeGuest != null) {
      caps = await activeGuest.readAuthCapabilities();
    }
    if (!mounted) return;
    _update(() {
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
    _update(() {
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
    _update(() {
      _claimingGuestBrain = false;
      _pendingCloudChallenge = null;
      _phase = _Phase.probing;
      _client = null;
    });
    await WidgetsBinding.instance.endOfFrame;
    try {
      await previous?.signOut();
      store.clearStoredCredentials();
      final caps = previous != null
          ? await previous.readAuthCapabilities()
          : _caps;
      previous?.close();
      if (mounted) {
        _update(() {
          _caps = caps;
          _phase = _Phase.login;
          _loginError = null;
        });
      }
    } on Object {
      if (mounted) {
        _update(() {
          _phase = _Phase.logoutFailed;
          _client = previous;
        });
      }
    }
  }
}
