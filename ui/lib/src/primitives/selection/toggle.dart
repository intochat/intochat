import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:mix/mix.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../core/focus_stops.dart';
import '../core/style.dart';
import '../core/ui_control_surface.dart';

/// Headless switch primitive (`FigCraft` `Control/Switch`, `DESIGN.md` §11.7):
/// - `36 × 20px` pill track (`surfaceSunk` + `borderInput` when off, `accent` when on)
/// - `14px` circular thumb (`onAccent` when on, `borderStrong` when off)
/// - First-class [locked] state (`lock` 13px Lucide glyph + [lockedReason] tooltip, `45%` opacity)
/// - [Stop] + [SelectionRing] keyboard navigation.
final class UiMixToggle extends StatefulWidget {
  const UiMixToggle({
    super.key,
    required this.value,
    required this.onChanged,
    this.label = '',
    this.enabled = true,
    this.locked = false,
    this.lockedReason,
    this.style = const UiStyleData(
      tone: 'accent',
      motion: UiMotionPreset.spring,
    ),
    this.semanticsId,
    this.semanticLabel,
  });

  final bool value;
  final ValueChanged<bool>? onChanged;
  final String label;
  final bool enabled;
  final bool locked;
  final String? lockedReason;
  final UiStyleData style;
  final String? semanticsId;
  final String? semanticLabel;

  @override
  State<UiMixToggle> createState() => _UiMixToggleState();
}

class _UiMixToggleState extends State<UiMixToggle> {
  bool _hovered = false;
  bool _focused = false;

  @override
  Widget build(BuildContext context) {
    final colors = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final isInteractive =
        widget.enabled && !widget.locked && widget.onChanged != null;
    final resolved = widget.style.resolve(
      hovered: _hovered && isInteractive,
      focused: _focused && isInteractive,
    );
    final activeBg = UiStyleMapper.resolveToneBackground(colors, resolved.tone);
    final trackColor = widget.value ? activeBg : colors.recessed;
    final thumbColor = widget.value ? colors.onAccent : colors.borderStrong;
    final borderColor = _focused
        ? colors.accent
        : _hovered && isInteractive
        ? colors.accent
        : widget.value
        ? activeBg
        : colors.inputBorder;
    final duration = resolved.motion.duration;
    final curve = resolved.motion.curve;

    Widget toggle = Stop(
      onActivate: isInteractive ? () => widget.onChanged!(!widget.value) : null,
      builder: (context, stopView) => NakedToggle(
        value: widget.value,
        enabled: isInteractive,
        asSwitch: true,
        semanticLabel:
            widget.semanticLabel ??
            (widget.label.isEmpty ? 'Toggle' : widget.label),
        onChanged: isInteractive ? widget.onChanged : null,
        onHoverChange: (hovered) {
          if (_hovered == hovered) return;
          setState(() => _hovered = hovered);
        },
        onFocusChange: (focused) {
          if (_focused == focused) return;
          setState(() => _focused = focused);
        },
        child: Opacity(
          opacity: isInteractive ? 1.0 : 0.45,
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (widget.locked) ...[
                Icon(LucideIcons.lock, size: 13, color: colors.muted),
                const SizedBox(width: 6),
              ],
              SelectionRing(
                on: _focused || stopView.selected,
                radius: 999,
                child: Box(
                  key: const ValueKey('ui_toggle_track'),
                  style: BoxStyler()
                      .width(36)
                      .height(20)
                      .padding(EdgeInsetsGeometryMix.all(2))
                      .color(trackColor)
                      .borderRadius(
                        BorderRadiusGeometryMix.circular(
                          resolved.radius ?? 999,
                        ),
                      )
                      .border(
                        BoxBorderMix.all(
                          BorderSideMix.color(borderColor)
                              .width(_focused ? 1.5 : 1.0),
                        ),
                      )
                      .animate(
                        AnimationConfig.curve(duration: duration, curve: curve),
                      ),
                  child: AnimatedAlign(
                    duration: duration,
                    curve: curve,
                    alignment: widget.value
                        ? Alignment.centerRight
                        : Alignment.centerLeft,
                    child: Container(
                      width: 14,
                      height: 14,
                      decoration: BoxDecoration(
                        color: thumbColor,
                        shape: BoxShape.circle,
                      ),
                    ),
                  ),
                ),
              ),
              if (widget.label.isNotEmpty) ...[
                SizedBox(width: resolved.gap ?? 10),
                Text(
                  widget.label,
                  style: UiType.textStyle(
                    13.5,
                    weight: FontWeight.w500,
                    color: isInteractive ? colors.strong : colors.muted,
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
    );

    final reason = widget.lockedReason?.trim();
    if (widget.locked && reason != null && reason.isNotEmpty) {
      toggle = Tooltip(
        message: reason,
        waitDuration: tokens.hintDelay,
        child: toggle,
      );
    }

    if (widget.semanticsId == null) return toggle;
    return Semantics(
      identifier: widget.semanticsId,
      toggled: widget.value,
      child: toggle,
    );
  }
}
