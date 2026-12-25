import 'dart:math' as math;

import 'package:flutter/widgets.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/icons/ui_icon.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../overlays/tooltip.dart';
import '../surfaces/surface.dart';

part 'text_field_parts.dart';

final class UiMixField extends StatefulWidget {
  const UiMixField({
    super.key,
    required this.label,
    this.controller,
    this.placeholder,
    this.error,
    this.secret = false,
    this.clearable = false,
    this.showSecretToggle = true,
    this.leadingIcon,
    this.prefix,
    this.suffix,
    this.large = false,
    this.tabularFigures = false,
    this.keyboardType,
    this.onSubmitted,
    this.onChanged,
    this.focusNode,
    this.enabled = true,
    this.multiline = false,
    this.helper,
    this.textInputAction,
    this.fieldKey,
    this.autofillHints,
    this.autofocus = false,
    this.autocorrect = true,
  });

  final String label;
  final TextEditingController? controller;
  final String? placeholder;
  final String? error;
  final bool secret;
  final bool clearable;
  final bool showSecretToggle;

  final String? leadingIcon;

  final Widget? prefix;

  final Widget? suffix;

  final bool large;

  final bool tabularFigures;

  final TextInputType? keyboardType;
  final ValueChanged<String>? onSubmitted;
  final ValueChanged<String>? onChanged;
  final FocusNode? focusNode;
  final bool enabled;
  final bool multiline;
  final String? helper;
  final TextInputAction? textInputAction;
  final Key? fieldKey;
  final Iterable<String>? autofillHints;
  final bool autofocus;
  final bool autocorrect;

  @override
  State<UiMixField> createState() => _UiMixFieldState();
}

class _UiMixFieldState extends State<UiMixField> {
  FocusNode? _ownFocus;
  TextEditingController? _ownController;
  bool _hover = false;
  late bool _obscured = widget.secret;

  FocusNode get _focus => widget.focusNode ?? (_ownFocus ??= FocusNode());
  TextEditingController get _effectiveController =>
      widget.controller ?? (_ownController ??= TextEditingController());

  @override
  void initState() {
    super.initState();
    _focus.addListener(_refresh);
    _effectiveController.addListener(_refresh);
  }

  @override
  void didUpdateWidget(UiMixField old) {
    super.didUpdateWidget(old);
    if (old.secret != widget.secret) {
      _obscured = widget.secret;
    }
    final previousFocus = old.focusNode ?? _ownFocus;
    if (previousFocus != _focus) {
      previousFocus?.removeListener(_refresh);
      _focus.addListener(_refresh);
    }
    if (old.controller != widget.controller) {
      old.controller?.removeListener(_refresh);
      _ownController?.removeListener(_refresh);
      _effectiveController.addListener(_refresh);
    }
  }

  void _refresh() {
    if (mounted) setState(() {});
  }

  void _clearText() {
    if (!widget.enabled) return;
    _effectiveController.clear();
    widget.onChanged?.call('');
    _focus.requestFocus();
  }

  @override
  void dispose() {
    _focus.removeListener(_refresh);
    _effectiveController.removeListener(_refresh);
    _ownFocus?.dispose();
    _ownController?.dispose();
    super.dispose();
  }

  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildField(context);
}
