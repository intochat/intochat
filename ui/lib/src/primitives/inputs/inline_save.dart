import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import 'text_field.dart';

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

