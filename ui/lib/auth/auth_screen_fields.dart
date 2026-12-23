part of 'auth_screen.dart';

extension _AuthScreenFields on _AuthScreenState {
  Widget _buildHeader(UiTypeSet type, UiTokens tokens) => Row(
    children: [
      ClipRRect(
        borderRadius: BorderRadius.circular(tokens.xs),
        child: SvgPicture.asset(
          'assets/brand/ic-mark.svg',
          width: 26,
          height: 26,
          semanticsLabel: 'IntoChat mark',
        ),
      ),
      const SizedBox(width: 10),
      Text('IntoChat', style: type.title),
    ],
  );

  Widget _buildCodeField() => UiMixField(
    key: const Key('login-verification-code'),
    label: 'Verification code',
    controller: _code,
    enabled: !_busy,
    autofocus: true,
    autocorrect: false,
    tabularFigures: true,
    textInputAction: TextInputAction.done,
    helper: '6-digit code',
    onSubmitted: (_) => _submit(),
  );

  Widget _buildCredentialFields(UiColors colors, UiTokens tokens) => Column(
    children: [
      UiMixField(
        key: const Key('login-username'),
        label: _emailMode ? 'Email' : 'Username',
        controller: _identifier,
        enabled: !_busy,
        autofocus: true,
        autocorrect: false,
        autofillHints: [
          _emailMode ? AutofillHints.email : AutofillHints.username,
        ],
        textInputAction: TextInputAction.next,
        error: _identifierError,
        onChanged: (_) {
          if (_validate) _repaint();
        },
        onSubmitted: (_) => _passwordFocus.requestFocus(),
      ),
      const SizedBox(height: 14),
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
        onChanged: (_) {
          if (_validate) _repaint();
        },
        onSubmitted: (_) =>
            _register ? _confirmFocus.requestFocus() : _submit(),
        suffix: SizedBox.square(
          dimension: 34,
          child: IconButton(
            tooltip: _reveal ? 'Hide password' : 'Show password',
            padding: EdgeInsets.zero,
            color: colors.muted,
            onPressed: _busy ? null : _toggleReveal,
            icon: Icon(uiIcon(_reveal ? 'eye-off' : 'eye'), size: uiIconSize),
          ),
        ),
      ),
      if (_register) ...[
        const SizedBox(height: 14),
        UiMixField(
          key: const Key('login-confirm-password'),
          label: 'Confirm password',
          controller: _confirm,
          focusNode: _confirmFocus,
          enabled: !_busy,
          secret: !_reveal,
          autocorrect: false,
          autofillHints: const [AutofillHints.newPassword],
          textInputAction: TextInputAction.done,
          error: _confirmError,
          onChanged: (_) {
            if (_validate) _repaint();
          },
          onSubmitted: (_) => _submit(),
        ),
      ],
    ],
  );

  Widget _buildErrorBanner(
    String error,
    UiColors colors,
    UiTypeSet type,
    UiTokens tokens,
  ) => Semantics(
    liveRegion: true,
    child: Container(
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
      decoration: BoxDecoration(
        color: colors.errorBg,
        borderRadius: BorderRadius.circular(tokens.radiusSmall),
        border: Border.all(color: colors.error.withValues(alpha: 0.35)),
      ),
      child: Text(
        error,
        key: const Key('login-error'),
        style: type.toast.copyWith(color: colors.strong),
      ),
    ),
  );
}
