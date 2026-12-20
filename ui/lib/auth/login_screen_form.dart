part of 'login_screen.dart';

extension _LoginScreenForm on _LoginScreenState {
  Widget _buildFormColumn(BuildContext context, Widget brandHeader) {
    final colors = UiColors.of(context);
    final type = UiType.of(context);
    final tokens = UiTokens.of(context);
    return AutofillGroup(
      onDisposeAction: AutofillContextAction.cancel,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          brandHeader,
          const SizedBox(height: 36),
          Text(
            (widget.onVerifyCode != null
                    ? 'Verify account'
                    : widget.claimingGuestBrain
                    ? 'Save your brain'
                    : (_register ? 'Get started' : 'Welcome back'))
                .toUpperCase(),
            style: type.menuLabel,
          ),
          const SizedBox(height: 7),
          Text(
            widget.onVerifyCode != null
                ? 'Enter verification code'
                : _register
                ? (widget.claimingGuestBrain
                      ? 'Save your Brain to an account'
                      : 'Create your IntoChat account')
                : 'Log in to IntoChat',
            style: type.heading,
          ),
          const SizedBox(height: 9),
          Text(
            widget.onVerifyCode != null
                ? (widget.pendingChallengeLabel ??
                      'Enter the 6-digit code sent to your email.')
                : widget.claimingGuestBrain
                ? 'Keep your Day-0 conversations and memories permanently.'
                : _register
                ? 'Your own space to bring your ideas to life.'
                : 'Use your account to continue.',
            style: type.bodyMuted,
          ),
          const SizedBox(height: 28),
          if (widget.onVerifyCode != null) ...[
            UiMixField(
              key: const Key('login-verification-code'),
              label: 'Verification code',
              controller: _code,
              enabled: !_busy,
              autofocus: true,
              autocorrect: false,
              tabularFigures: true,
              textInputAction: TextInputAction.done,
              helper: '6-digit code',
              onChanged: _edited,
              onSubmitted: (_) => _submit(),
            ),
          ] else ...[
            if (widget.onGoogleSignIn != null) ...[
              UiMixButton.preset(
                key: const Key('login-google'),
                label: 'Continue with Google',
                style: UiMixButtonStyle.secondary,
                onPressed: _busy ? null : widget.onGoogleSignIn,
                fullWidth: true,
              ),
              const SizedBox(height: 16),
              Row(
                children: [
                  Expanded(
                    child: Divider(
                      color: colors.hairline,
                      height: 1,
                      thickness: 1,
                    ),
                  ),
                  Padding(
                    padding: const EdgeInsets.symmetric(horizontal: 12),
                    child: Text('or', style: type.bodyMuted),
                  ),
                  Expanded(
                    child: Divider(
                      color: colors.hairline,
                      height: 1,
                      thickness: 1,
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 16),
            ],
            UiMixField(
              key: const Key('login-username'),
              label: widget.emailMode ? 'Email' : 'Username',
              controller: _username,
              enabled: !_busy,
              autofocus: true,
              autofillHints: [
                widget.emailMode ? AutofillHints.email : AutofillHints.username,
              ],
              autocorrect: false,
              textInputAction: TextInputAction.next,
              error: _usernameError,
              helper: _register && !widget.emailMode
                  ? 'Lowercase letters, numbers and hyphens. Up to 80 characters.'
                  : null,
              onChanged: _edited,
              onSubmitted: (_) => _passwordFocus.requestFocus(),
            ),
            const SizedBox(height: 16),
            UiMixField(
              key: const Key('login-password'),
              label: 'Password',
              controller: _password,
              focusNode: _passwordFocus,
              enabled: !_busy,
              secret: !_reveal,
              autocorrect: false,
              autofillHints: [
                _register ? AutofillHints.newPassword : AutofillHints.password,
              ],
              textInputAction: _register
                  ? TextInputAction.next
                  : TextInputAction.done,
              error: _passwordError,
              helper: _register ? 'Use 12–256 characters.' : null,
              onChanged: _edited,
              onSubmitted: (_) =>
                  _register ? _confirmationFocus.requestFocus() : _submit(),
              suffix: SizedBox.square(
                dimension: 34,
                child: IconButton(
                  tooltip: _reveal ? 'Hide password' : 'Show password',
                  padding: EdgeInsets.zero,
                  color: colors.muted,
                  style: IconButton.styleFrom(
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(tokens.radiusSmall),
                    ),
                  ),
                  onPressed: _busy
                      ? null
                      : () => _update(() => _reveal = !_reveal),
                  icon: Icon(
                    uiIcon(_reveal ? 'eye-off' : 'eye'),
                    size: uiIconSize,
                  ),
                ),
              ),
            ),
            if (_register) ...[
              const SizedBox(height: 16),
              UiMixField(
                key: const Key('login-confirm-password'),
                label: 'Confirm password',
                controller: _confirmation,
                focusNode: _confirmationFocus,
                enabled: !_busy,
                secret: !_reveal,
                autocorrect: false,
                autofillHints: const [AutofillHints.newPassword],
                textInputAction: TextInputAction.done,
                error: _confirmationError,
                onChanged: _edited,
                onSubmitted: (_) => _submit(),
              ),
            ],
          ],
          if (_error case final error?) ...[
            const SizedBox(height: 16),
            Semantics(
              liveRegion: true,
              child: Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 12,
                  vertical: 10,
                ),
                decoration: BoxDecoration(
                  color: colors.errorBg,
                  borderRadius: BorderRadius.circular(tokens.radiusSmall),
                  border: Border.all(
                    color: colors.error.withValues(alpha: 0.35),
                  ),
                ),
                child: Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Icon(
                      uiIcon('alert'),
                      size: uiIconSize,
                      color: colors.error,
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        error,
                        key: const Key('login-error'),
                        style: type.toast.copyWith(color: colors.strong),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ],
          const SizedBox(height: 16),
          UiMixButton.preset(
            key: const Key('login-submit'),
            label: widget.onVerifyCode != null
                ? (_busy ? 'Verifying…' : 'Verify & continue')
                : _busy
                ? (_register ? 'Creating account…' : 'Signing in…')
                : (_register ? 'Create account' : 'Sign in'),
            onPressed: _busy ? null : _submit,
            loading: _busy,
            fullWidth: true,
          ),
          if (widget.onVerifyCode != null &&
              widget.onDismissChallenge != null) ...[
            const SizedBox(height: 16),
            Center(
              child: UiMixButton.preset(
                label: 'Use a different email',
                style: UiMixButtonStyle.link,
                onPressed: _busy ? null : widget.onDismissChallenge,
              ),
            ),
          ] else if (widget.onRegister != null) ...[
            const SizedBox(height: 24),
            Wrap(
              alignment: WrapAlignment.center,
              crossAxisAlignment: WrapCrossAlignment.center,
              spacing: 4,
              children: [
                Text(
                  _register ? 'Already have an account?' : 'No account?',
                  style: type.bodyMuted,
                ),
                UiMixButton.preset(
                  label: _register ? 'Sign in' : 'Create account',
                  style: UiMixButtonStyle.link,
                  onPressed: _busy ? null : _switchMode,
                ),
              ],
            ),
          ] else if (widget.emailMode) ...[
            const SizedBox(height: 24),
            Text(
              'Cloud access is invite-only. Contact vlad@intochat.io to request an account, or run IntoChat locally.',
              key: const Key('login-invite-only-notice'),
              textAlign: TextAlign.center,
              style: type.bodyMuted,
            ),
          ],
          if (widget.onSwitchBrainTarget != null) ...[
            const SizedBox(height: 16),
            Center(
              child: UiMixButton.preset(
                key: const Key('login-switch-brain-target'),
                label: 'Switch Brain or Pair PC',
                style: UiMixButtonStyle.link,
                onPressed: _busy ? null : widget.onSwitchBrainTarget,
              ),
            ),
          ],
        ],
      ),
    );
  }
}
