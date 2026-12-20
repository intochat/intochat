import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

part 'login_screen_form.dart';

final class LoginScreen extends StatefulWidget {
  const LoginScreen({
    super.key,
    required this.onSubmit,
    this.onRegister,
    this.onGoogleSignIn,
    this.onSwitchBrainTarget,
    this.onCancel,
    this.emailMode = false,
    this.initialRegister = false,
    this.claimingGuestBrain = false,
    this.pendingChallengeLabel,
    this.onVerifyCode,
    this.onDismissChallenge,
    this.initialUsername = '',
    this.errorMessage,
  });
  final Future<String?> Function(String username, String password) onSubmit;
  final Future<String?> Function(String username, String password)? onRegister;
  final VoidCallback? onGoogleSignIn;
  final VoidCallback? onSwitchBrainTarget;
  final VoidCallback? onCancel;
  final bool emailMode;
  final bool initialRegister;
  final bool claimingGuestBrain;
  final String? pendingChallengeLabel;
  final Future<String?> Function(String code)? onVerifyCode;
  final VoidCallback? onDismissChallenge;
  final String initialUsername;
  final String? errorMessage;
  @override
  State<LoginScreen> createState() => _LoginScreenState();
}

final class _LoginScreenState extends State<LoginScreen> {
  late final _username = TextEditingController(text: widget.initialUsername);
  final _password = TextEditingController();
  final _confirmation = TextEditingController();
  final _code = TextEditingController();
  final _passwordFocus = FocusNode();
  final _confirmationFocus = FocusNode();
  late String? _error = widget.errorMessage;
  bool _busy = false;
  late bool _register = widget.initialRegister && widget.onRegister != null;
  bool _reveal = false;
  bool _validate = false;

  @override
  void dispose() {
    _username.dispose();
    _password.dispose();
    _confirmation.dispose();
    _code.dispose();
    _passwordFocus.dispose();
    _confirmationFocus.dispose();
    super.dispose();
  }

  String? get _usernameError {
    if (!_validate) return null;
    final name = _username.text.trim();
    if (name.isEmpty) {
      return widget.emailMode ? 'Enter your email.' : 'Enter your username.';
    }
    if (widget.emailMode) {
      if (!name.contains('@') || !name.contains('.')) {
        return 'Enter a valid email address.';
      }
      return null;
    }
    if (_register &&
        (name.length > 80 || !RegExp(r'^[a-z0-9][a-z0-9-]*$').hasMatch(name))) {
      return 'Use lowercase letters, numbers and hyphens.';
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

  String? get _confirmationError {
    if (!_validate || !_register) return null;
    final value = _confirmation.text;
    if (value.isEmpty) return 'Confirm your password.';
    if (value != _password.text) return 'Passwords do not match.';
    return null;
  }

  Future<void> _submit() async {
    if (_busy) return;
    if (widget.onVerifyCode != null) {
      final trimmedCode = _code.text.trim();
      if (trimmedCode.length < 6) {
        setState(() => _error = 'Enter your 6-digit verification code.');
        return;
      }
      setState(() {
        _busy = true;
        _error = null;
      });
      String? failure;
      try {
        failure = await widget.onVerifyCode!(trimmedCode);
      } on Object {
        failure = 'Unable to verify code. Please try again.';
      }
      if (!mounted) return;
      setState(() {
        _busy = false;
        _error = failure;
      });
      return;
    }
    setState(() => _validate = true);
    if (_usernameError != null ||
        _passwordError != null ||
        _confirmationError != null) {
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    String? failure;
    try {
      failure = await (_register ? widget.onRegister! : widget.onSubmit)(
        _username.text.trim(),
        _password.text,
      );
      if (failure == null) TextInput.finishAutofillContext();
    } on Object {
      failure = 'Unable to connect. Please try again.';
    }
    if (!mounted) return;
    setState(() {
      _busy = false;
      _error = failure;
    });
  }

  void _switchMode() {
    _password.clear();
    _confirmation.clear();
    setState(() {
      _register = !_register;
      _error = null;
      _reveal = false;
      _validate = false;
    });
  }

  void _edited(String _) {
    if (_validate) setState(() {});
  }

  void _update(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final type = UiType.of(context);
    final tokens = UiTokens.of(context);

    final brandHeader = Row(
      mainAxisAlignment: MainAxisAlignment.spaceBetween,
      children: [
        Row(
          mainAxisSize: MainAxisSize.min,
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
        ),
        if (widget.onCancel != null)
          UiMixButton.preset(
            key: const Key('login-cancel-claim'),
            label: 'Back to workspace',
            style: UiMixButtonStyle.link,
            onPressed: _busy ? null : widget.onCancel,
          ),
      ],
    );

    final formColumn = _buildFormColumn(context, brandHeader);

    final onboardingAside = Container(
      padding: const EdgeInsets.all(28),
      decoration: BoxDecoration(
        color: colors.surfaceSunk,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: colors.borderHairline),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Center(
            child: SvgPicture.asset(
              'assets/illustrations/onboarding_gi_compounding.svg',
              width: 280,
              height: 158,
              semanticsLabel:
                  'Goal-directed intelligence compounding illustration',
            ),
          ),
          const SizedBox(height: 20),
          Text(
            'Your personal brain, compounding with every turn.',
            style: UiType.textStyle(
              15,
              weight: FontWeight.w600,
              color: colors.textStrong,
            ),
          ),
          const SizedBox(height: 6),
          Text(
            'Verified skills, sealed secrets, and end-to-end encrypted spaces that stay under your custody.',
            style: UiType.textStyle(13, color: colors.textMuted, height: 1.45),
          ),
        ],
      ),
    );

    return Scaffold(
      backgroundColor: colors.page,
      body: SafeArea(
        child: LayoutBuilder(
          builder: (context, constraints) {
            final wide = constraints.maxWidth >= 880;
            return Center(
              child: SingleChildScrollView(
                padding: EdgeInsets.symmetric(
                  horizontal: wide ? 40 : 20,
                  vertical: 28,
                ),
                child: ConstrainedBox(
                  constraints: BoxConstraints(maxWidth: wide ? 860 : 440),
                  child: Container(
                    padding: EdgeInsets.all(wide ? 32 : 24),
                    decoration: BoxDecoration(
                      color: colors.surfaceCard,
                      borderRadius: BorderRadius.circular(tokens.panel),
                      border: Border.all(color: colors.borderHairline),
                      boxShadow: UiShadows.lg(colors),
                    ),
                    child: wide
                        ? Row(
                            crossAxisAlignment: CrossAxisAlignment.center,
                            children: [
                              Expanded(flex: 5, child: formColumn),
                              const SizedBox(width: 32),
                              Expanded(flex: 4, child: onboardingAside),
                            ],
                          )
                        : formColumn,
                  ),
                ),
              ),
            );
          },
        ),
      ),
    );
  }
}
