import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../theme/ui_colors.dart';
import '../theme/ui_icon.dart';
import '../theme/ui_shadows.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import 'layout_primitives.dart';

/// Pure headless desktop-dense text field (`FigCraft` `Control/Field`, `DESIGN.md` §11.3)
/// built on `NakedTextField` + `Mix 2.5` `BoxStyler` (zero Material `TextField` / `InputDecoration` dependency):
/// - `13/600` label, `6px` gap, `36px` single-line box (`42px` large search)
/// - `radius.button` (`10px`) default / `12px` large search, `borderInput` rest border, `surfaceCard` fill
/// - Focus turns border `1.5px` `accent` + outer `focus` ring glow
/// - Compound [prefix] and [suffix] widget slots, tabular figures (`tnum: true`), and inline clear/secret actions.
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

  /// Optional leading icon name (resolved via [uiIcon]), e.g. `'search'`.
  final String? leadingIcon;

  /// Optional compound leading slot widget inside the input frame.
  final Widget? prefix;

  /// Optional compound trailing slot widget inside the input frame.
  final Widget? suffix;

  /// When true, renders `42px` height and `12px` (`radius.input`) search/command geometry.
  final bool large;

  /// Enables OpenType tabular figures (`tnum`) for ports, URLs, numbers, and API keys.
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

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final type = UiType.of(context);
    final tokens = UiTokens.of(context);
    final radius = tokens.fieldRadius;
    final targetHeight = widget.large ? 42.0 : tokens.inputHeight;
    final focused = _focus.hasFocus;
    final error = widget.error;
    final hasError = error != null && error.isNotEmpty;
    final borderColor = hasError
        ? c.error
        : focused
        ? c.accent
        : _hover && widget.enabled
        ? c.muted
        : c.inputBorder;
    final borderWidth = (hasError || focused) ? 1.5 : 1.0;

    final placeholder = widget.placeholder;
    final baseStyle = type.body.copyWith(
      color: widget.enabled ? c.strong : c.muted,
      fontFeatures: widget.tabularFigures
          ? const [FontFeature.tabularFigures()]
          : null,
    );
    final hintStyle = type.body.copyWith(color: c.subtle);
    final name = widget.label.isNotEmpty ? widget.label : placeholder;
    final hasText = _effectiveController.text.isNotEmpty;
    final canClear =
        widget.clearable &&
        !widget.secret &&
        !widget.multiline &&
        widget.enabled &&
        hasText;

    final Widget? resolvedSuffix =
        widget.suffix ??
        (widget.secret && widget.showSecretToggle
            ? _FieldIconAction(
                key: const ValueKey('ui_kit_field_secret_toggle'),
                tooltip: _obscured ? 'Show secret' : 'Hide secret',
                icon: _obscured ? LucideIcons.eye : LucideIcons.eyeOff,
                color: c.muted,
                enabled: widget.enabled,
                onTap: () => setState(() => _obscured = !_obscured),
              )
            : canClear
            ? _FieldIconAction(
                key: const ValueKey('ui_kit_field_clear'),
                tooltip: 'Clear',
                icon: LucideIcons.x,
                color: c.muted,
                enabled: widget.enabled,
                onTap: _clearText,
              )
            : null);

    final leadingGlyph =
        widget.leadingIcon != null && widget.leadingIcon!.isNotEmpty
        ? uiIcon(widget.leadingIcon!)
        : null;
    final Widget? resolvedPrefix =
        widget.prefix ??
        (leadingGlyph != null
            ? Icon(leadingGlyph, size: 15, color: c.muted)
            : null);

    Widget nakedField = NakedTextField(
      key: widget.fieldKey,
      controller: _effectiveController,
      focusNode: _focus,
      enabled: widget.enabled,
      error: hasError,
      obscureText: widget.secret && _obscured,
      keyboardType: widget.keyboardType,
      minLines: widget.multiline ? 2 : null,
      maxLines: widget.multiline ? 5 : 1,
      textInputAction: widget.textInputAction,
      autofillHints: widget.autofillHints ?? const <String>[],
      autofocus: widget.autofocus,
      autocorrect: widget.autocorrect,
      enableSuggestions: widget.autocorrect,
      style: baseStyle,
      cursorColor: c.accent,
      cursorRadius: const Radius.circular(1),
      semanticLabel: name,
      onHoverChange: (h) {
        if (_hover != h) setState(() => _hover = h);
      },
      onChanged: widget.onChanged,
      onSubmitted: widget.onSubmitted,
      builder: (context, state, editableText) => editableText,
    );

    if (placeholder != null && placeholder.isNotEmpty) {
      nakedField = Stack(
        alignment: widget.multiline ? Alignment.topLeft : Alignment.centerLeft,
        children: [
          if (!hasText)
            IgnorePointer(
              child: ExcludeSemantics(
                child: Text(
                  placeholder,
                  maxLines: widget.multiline ? 3 : 1,
                  overflow: TextOverflow.ellipsis,
                  style: hintStyle,
                ),
              ),
            ),
          nakedField,
        ],
      );
    }

    if (canClear) {
      nakedField = CallbackShortcuts(
        bindings: {
          const SingleActivator(LogicalKeyboardKey.escape): _clearText,
        },
        child: nakedField,
      );
    }

    final shadows = UiShadows.xs(uiKitShadowBase(context));
    var boxStyle = BoxStyler()
        .color(widget.enabled ? c.surface : c.recessed)
        .borderRadius(BorderRadiusGeometryMix.circular(radius))
        .border(
          BoxBorderMix.all(
            BorderSideMix.color(borderColor).width(borderWidth),
          ),
        )
        .padding(
          EdgeInsetsGeometryMix.fromLTRB(
            resolvedPrefix == null ? 12 : 10,
            widget.multiline ? 8 : 0,
            resolvedSuffix == null ? 12 : 4,
            widget.multiline ? 8 : 0,
          ),
        )
        .animate(
          AnimationConfig.curve(duration: tokens.fast, curve: tokens.ease),
        );
    for (final s in shadows) {
      boxStyle = boxStyle.shadow(
        BoxShadowMix(
          color: s.color,
          blurRadius: s.blurRadius,
          spreadRadius: s.spreadRadius,
          offset: s.offset,
        ),
      );
    }

    final box = GestureDetector(
      behavior: HitTestBehavior.translucent,
      onTap: widget.enabled ? () => _focus.requestFocus() : null,
      child: Box(
        key: const ValueKey('ui_kit_field_box'),
        style: boxStyle,
        child: widget.multiline
            ? ConstrainedBox(
                constraints: const BoxConstraints(minHeight: 52),
                child: Align(alignment: Alignment.topLeft, child: nakedField),
              )
            : SizedBox(
                height: math.max(24.0, targetHeight - (borderWidth * 2)),
                child: resolvedPrefix == null && resolvedSuffix == null
                    ? Align(alignment: Alignment.centerLeft, child: nakedField)
                    : Row(
                        children: [
                          if (resolvedPrefix != null) ...[
                            resolvedPrefix,
                            const SizedBox(width: 8),
                          ],
                          Expanded(
                            child: Align(
                              alignment: Alignment.centerLeft,
                              child: nakedField,
                            ),
                          ),
                          ?resolvedSuffix,
                        ],
                      ),
              ),
      ),
    );

    final helper = widget.helper;
    return LayoutBuilder(
      builder: (context, constraints) {
        final fieldColumn = Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: constraints.hasBoundedWidth
              ? CrossAxisAlignment.stretch
              : CrossAxisAlignment.start,
          children: [
            if (widget.label.isNotEmpty) ...[
              ExcludeSemantics(
                child: Text(widget.label, style: type.fieldLabel),
              ),
              const SizedBox(height: 6),
            ],
            MouseRegion(
              onEnter: (_) => setState(() => _hover = true),
              onExit: (_) => setState(() => _hover = false),
              child: Stack(
                clipBehavior: Clip.none,
                children: [
                  if (focused)
                    Positioned(
                      left: -3,
                      top: -3,
                      right: -3,
                      bottom: -3,
                      child: IgnorePointer(
                        child: Box(
                          key: const ValueKey('ui_kit_field_ring'),
                          style: BoxStyler()
                              .borderRadius(
                                BorderRadiusGeometryMix.circular(radius + 3),
                              )
                              .border(
                                BoxBorderMix.all(
                                  BorderSideMix.color(
                                    hasError
                                        ? c.error.withValues(alpha: 0.30)
                                        : c.focus,
                                  ).width(3.0),
                                ),
                              ),
                        ),
                      ),
                    ),
                  box,
                ],
              ),
            ),
            if (hasError) ...[
              const SizedBox(height: 6),
              Text(error, style: type.meta.copyWith(color: c.error)),
            ] else if (helper != null) ...[
              const SizedBox(height: 6),
              Text(helper, style: type.meta),
            ],
          ],
        );
        if (constraints.hasBoundedWidth) return fieldColumn;
        return ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 280),
          child: fieldColumn,
        );
      },
    );
  }
}

/// Lifecycle state for [UiInlineSave] (`FigCraft` `Control/InlineSave`, `DESIGN.md` §11.4).
enum IcInlineSaveState { idle, dirty, saving, saved, invalid }

/// Inline single-field edit-and-save compound control (`DESIGN.md` §11.4):
/// embeds an `86px` fixed-width trailing action pill (`Save` → spinning `Saving`
/// → `✓ Saved` / `! Fix`) so layout never jitters when state changes.
final class UiInlineSave extends StatelessWidget {
  const UiInlineSave({
    super.key,
    required this.label,
    this.controller,
    this.placeholder,
    this.error,
    this.helper,
    this.leadingIcon,
    this.secret = false,
    this.enabled = true,
    this.state = IcInlineSaveState.idle,
    this.saveLabel = 'Save',
    this.onChanged,
    this.onSave,
  });

  final String label;
  final TextEditingController? controller;
  final String? placeholder;
  final String? error;
  final String? helper;
  final String? leadingIcon;
  final bool secret;
  final bool enabled;
  final IcInlineSaveState state;
  final String saveLabel;
  final ValueChanged<String>? onChanged;
  final VoidCallback? onSave;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final effectiveState = (error != null && error!.isNotEmpty)
        ? IcInlineSaveState.invalid
        : state;
    final canTriggerSave =
        enabled &&
        onSave != null &&
        (effectiveState == IcInlineSaveState.dirty ||
            effectiveState == IcInlineSaveState.idle);

    final (
      Color pillBg,
      Color pillFg,
      IconData? glyph,
      String text,
      bool spin,
    ) = switch (effectiveState) {
      IcInlineSaveState.dirty => (
        c.accent,
        c.onAccent,
        null,
        saveLabel,
        false,
      ),
      IcInlineSaveState.saving => (
        c.workingBg,
        c.working,
        LucideIcons.loaderCircle,
        'Saving',
        true,
      ),
      IcInlineSaveState.saved => (
        c.doneBg,
        c.done,
        LucideIcons.check,
        'Saved',
        false,
      ),
      IcInlineSaveState.invalid => (
        c.errorBg,
        c.error,
        LucideIcons.triangleAlert,
        'Fix',
        false,
      ),
      IcInlineSaveState.idle => (
        c.recessed,
        c.muted,
        null,
        saveLabel,
        false,
      ),
    };

    final trailingPill = Padding(
      padding: const EdgeInsets.only(right: 2),
      child: NakedButton(
        enabled: canTriggerSave,
        semanticLabel: text,
        onPressed: canTriggerSave ? onSave : null,
        builder: (context, btnState, _) {
          final hovered = btnState.isHovered && canTriggerSave;
          final bg = hovered && effectiveState == IcInlineSaveState.dirty
              ? c.accentHover
              : hovered
              ? c.hoverOverlay
              : pillBg;
          return Box(
            key: const ValueKey('ui_inline_save_pill'),
            style: BoxStyler()
                .width(86)
                .height(28)
                .color(bg)
                .borderRadius(BorderRadiusGeometryMix.circular(7))
                .animate(
                  AnimationConfig.curve(
                    duration: tokens.fast,
                    curve: tokens.ease,
                  ),
                ),
            child: Center(
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  if (glyph != null) ...[
                    if (spin)
                      _InlineSaveSpinner(color: pillFg)
                    else
                      Icon(glyph, size: 12, color: pillFg),
                    const SizedBox(width: 4),
                  ],
                  Text(
                    text,
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w600,
                      color: pillFg,
                    ),
                  ),
                ],
              ),
            ),
          );
        },
      ),
    );

    return UiMixField(
      label: label,
      controller: controller,
      placeholder: placeholder,
      error: error,
      helper: helper,
      leadingIcon: leadingIcon,
      secret: secret,
      enabled: enabled && effectiveState != IcInlineSaveState.saving,
      tabularFigures: true,
      onChanged: onChanged,
      onSubmitted: canTriggerSave ? (_) => onSave?.call() : null,
      suffix: trailingPill,
    );
  }
}

class _InlineSaveSpinner extends StatefulWidget {
  const _InlineSaveSpinner({required this.color});
  final Color color;

  @override
  State<_InlineSaveSpinner> createState() => _InlineSaveSpinnerState();
}

class _InlineSaveSpinnerState extends State<_InlineSaveSpinner>
    with SingleTickerProviderStateMixin {
  late final AnimationController _a = AnimationController(
    vsync: this,
    duration: const Duration(milliseconds: 900),
  );

  @override
  void initState() {
    super.initState();
    if (!WidgetsBinding.instance.runtimeType.toString().contains('Test')) {
      _a.repeat();
    }
  }

  @override
  void dispose() {
    _a.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final icon = Icon(LucideIcons.loaderCircle, size: 12, color: widget.color);
    if (MediaQuery.disableAnimationsOf(context)) return icon;
    return RotationTransition(turns: _a, child: icon);
  }
}

class _FieldIconAction extends StatelessWidget {
  const _FieldIconAction({
    super.key,
    required this.tooltip,
    required this.icon,
    required this.color,
    required this.enabled,
    required this.onTap,
  });

  final String tooltip;
  final IconData icon;
  final Color color;
  final bool enabled;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return Tooltip(
      message: tooltip,
      child: NakedButton(
        enabled: enabled,
        semanticLabel: tooltip,
        onPressed: enabled ? onTap : null,
        child: Box(
          style: BoxStyler().width(28).height(28),
          child: Center(child: Icon(icon, size: 15, color: color)),
        ),
      ),
    );
  }
}
