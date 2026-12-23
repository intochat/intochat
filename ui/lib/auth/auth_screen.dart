import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'auth_controller.dart';

part 'auth_screen_fields.dart';

final class AuthScreen extends StatefulWidget {
  const AuthScreen({super.key, required this.state, required this.controller});

  final AuthUnauthenticated state;
  final AuthController controller;

  @override
  State<AuthScreen> createState() => _AuthScreenState();
}

final class _AuthScreenState extends State<AuthScreen> {
  late final _identifier = TextEditingController(text: widget.state.email);
  final _password = TextEditingController();
  final _confirm = TextEditingController();
  final _code = TextEditingController();
  final _passwordFocus = FocusNode();
  final _confirmFocus = FocusNode();

  late String? _error = widget.state.error;
  bool _busy = false;
  bool _register = false;
  bool _reveal = false;
  bool _validate = false;

  void _repaint() => setState(() {});
  void _toggleReveal() => setState(() => _reveal = !_reveal);

  bool get _isChallenge => widget.state.challenge != null;
  bool get _emailMode => widget.state.capabilities.cloudAuth;
  bool get _canRegister => widget.state.capabilities.selfRegister;

  @override
  void didUpdateWidget(covariant AuthScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.state.error != widget.state.error) {
      _error = widget.state.error;
    }
    if (oldWidget.state.challenge != widget.state.challenge) {
      _code.clear();
      _error = widget.state.error;
    }
  }

  @override
  void dispose() {
    _identifier.dispose();
    _password.dispose();
    _confirm.dispose();
    _code.dispose();
    _passwordFocus.dispose();
    _confirmFocus.dispose();
    super.dispose();
  }

  String? get _identifierError {
    if (!_validate) return null;
    final value = _identifier.text.trim();
    if (value.isEmpty) {
      return _emailMode ? 'Enter your email.' : 'Enter your username.';
    }
    if (_emailMode && (!value.contains('@') || !value.contains('.'))) {
      return 'Enter a valid email address.';
    }
    return null;
  }

  String? get _passwordError {
    if (!_validate) return null;
    final value = _password.text;
    if (value.isEmpty) return 'Enter your password.';
    if (_register && (value.length < 12 || value.length > 256)) {
      return 'Use 12–256 characters.';
    }
    return null;
  }

  String? get _confirmError {
    if (!_validate || !_register) return null;
    if (_confirm.text != _password.text) return 'Passwords do not match.';
    return null;
  }

  Future<void> _submit() async {
    if (_busy) return;
    if (_isChallenge) {
      final code = _code.text.trim();
      if (code.length < 6) {
        setState(() => _error = 'Enter your 6-digit verification code.');
        return;
      }
      await _runBusy(() => widget.controller.verifyCode(code));
      return;
    }
    setState(() => _validate = true);
    if (_identifierError != null ||
        _passwordError != null ||
        _confirmError != null) {
      return;
    }
    final failure = await _runBusy(
      () => widget.controller.submitCredentials(
        _identifier.text.trim(),
        _password.text,
        register: _register,
      ),
    );
    if (failure == null) TextInput.finishAutofillContext();
  }

  Future<String?> _runBusy(Future<String?> Function() action) async {
    setState(() {
      _busy = true;
      _error = null;
    });
    String? failure;
    try {
      failure = await action();
    } on Object {
      failure = 'Unable to connect. Please try again.';
    }
    if (!mounted) return failure;
    setState(() {
      _busy = false;
      _error = failure;
    });
    return failure;
  }

  void _toggleMode() {
    _password.clear();
    _confirm.clear();
    setState(() {
      _register = !_register;
      _error = null;
      _reveal = false;
      _validate = false;
    });
  }

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final type = UiType.of(context);
    final tokens = UiTokens.of(context);
    return Scaffold(
      backgroundColor: colors.page,
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.symmetric(horizontal: 20, vertical: 28),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 440),
              child: Container(
                padding: const EdgeInsets.all(28),
                decoration: BoxDecoration(
                  color: colors.surfaceCard,
                  borderRadius: BorderRadius.circular(tokens.panel),
                  border: Border.all(color: colors.borderHairline),
                  boxShadow: UiShadows.lg(colors),
                ),
                child: AutofillGroup(
                  onDisposeAction: AutofillContextAction.cancel,
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      _buildHeader(type, tokens),
                      const SizedBox(height: 28),
                      Text(
                        (_isChallenge
                                ? 'Verify account'
                                : _register
                                ? 'Get started'
                                : 'Welcome back')
                            .toUpperCase(),
                        style: type.menuLabel,
                      ),
                      const SizedBox(height: 6),
                      Text(
                        _isChallenge
                            ? 'Enter verification code'
                            : _register
                            ? 'Create your IntoChat account'
                            : 'Sign in to IntoChat',
                        style: type.heading,
                      ),
                      const SizedBox(height: 20),
                      if (_isChallenge)
                        _buildCodeField()
                      else ...[
                        if (widget.state.capabilities.googleSignIn) ...[
                          UiMixButton.preset(
                            key: const Key('login-google'),
                            label: 'Continue with Google',
                            style: UiMixButtonStyle.secondary,
                            onPressed: _busy
                                ? null
                                : widget.controller.signInWithGoogle,
                            fullWidth: true,
                          ),
                          const SizedBox(height: 16),
                        ],
                        _buildCredentialFields(colors, tokens),
                      ],
                      if (_error case final error?) ...[
                        const SizedBox(height: 14),
                        _buildErrorBanner(error, colors, type, tokens),
                      ],
                      const SizedBox(height: 16),
                      UiMixButton.preset(
                        key: const Key('login-submit'),
                        label: _isChallenge
                            ? (_busy ? 'Verifying…' : 'Verify & continue')
                            : _busy
                            ? (_register ? 'Creating account…' : 'Signing in…')
                            : (_register ? 'Create account' : 'Sign in'),
                        onPressed: _busy ? null : _submit,
                        loading: _busy,
                        fullWidth: true,
                      ),
                      if (_isChallenge) ...[
                        const SizedBox(height: 14),
                        Center(
                          child: UiMixButton.preset(
                            label: 'Use a different account',
                            style: UiMixButtonStyle.link,
                            onPressed: _busy
                                ? null
                                : widget.controller.dismissChallenge,
                          ),
                        ),
                      ] else if (_canRegister) ...[
                        const SizedBox(height: 18),
                        Center(
                          child: UiMixButton.preset(
                            label: _register
                                ? 'Already have an account? Sign in'
                                : 'No account? Create one',
                            style: UiMixButtonStyle.link,
                            onPressed: _busy ? null : _toggleMode,
                          ),
                        ),
                      ],
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
