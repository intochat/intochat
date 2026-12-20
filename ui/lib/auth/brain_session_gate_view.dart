part of 'brain_session_gate.dart';

extension _BrainSessionGateView on _BrainSessionGateState {
  Widget _buildGate(BuildContext context) {
    if (_phase == _Phase.onboarding) {
      return MaterialApp(
        title: 'IntoChat',
        debugShowCheckedModeBanner: false,
        theme: UiTheme.light('intochat'),
        home: WarmPaperOnboardingFlow(
          onComplete: (result) {
            widget.onOnboardingComplete?.call(result);
            if (!mounted) return;
            _update(() {
              _onboardingCompleted = true;
              _phase = _Phase.ready;
            });
          },
          onSkipAll: () {
            if (!mounted) return;
            _update(() {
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
      theme: UiTheme.light('intochat'),
      darkTheme: UiTheme.dark('intochat'),
      themeMode: UiTheme.modeFor('intochat'),
      home: _phase == _Phase.configureTarget
          ? BrainConnectionSetupScreen(
              onConnectTarget: _selectBrainTarget,
              onCancel: _phaseBeforeTargetSetup != null
                  ? _cancelTargetSetup
                  : null,
              initialTarget: IntoChatOSHostEnv.resolveUiBaseRaw(),
              scanLanPeers: widget.scanLanPeers,
            )
          : _phase == _Phase.localFailed || _phase == _Phase.connectionFailed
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
                                  _update(() => _phase = _Phase.probing);
                                  unawaited(
                                    _attempt(
                                      store.readStoredCredentials(),
                                      fromStartup: true,
                                    ),
                                  );
                                },
                              ),
                              if (!widget.isWebBrowser &&
                                  widget.usesDefaultEnvironmentFactory) ...[
                                const SizedBox(height: 12),
                                UiMixButton.preset(
                                  key: const Key('gate-switch-brain-target'),
                                  label: 'Switch Brain or Pair PC',
                                  style: UiMixButtonStyle.link,
                                  onPressed: _openTargetSetup,
                                ),
                              ],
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
              onGoogleSignIn:
                  (widget.isWebBrowser ||
                          !IntoChatOSHostEnv.isSovereignBareMetal()) &&
                      _caps.googleSignIn
                  ? _signInWithGoogle
                  : null,
              onSwitchBrainTarget:
                  !widget.isWebBrowser && widget.usesDefaultEnvironmentFactory
                  ? _openTargetSetup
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
                  ? () => _update(() {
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
