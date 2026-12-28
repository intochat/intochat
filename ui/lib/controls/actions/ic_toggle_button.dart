import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcToggleButton extends StatelessWidget {
  const IcToggleButton({
    super.key,
    required this.label,
    required this.isPressed,
    required this.onChanged,
    this.icon,
    this.size = IcControlSize.md,
    this.tooltip,
    this.semanticsId,
  });

  final String label;
  final bool isPressed;
  final ValueChanged<bool>? onChanged;
  final String? icon, tooltip, semanticsId;
  final IcControlSize size;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final enabled = onChanged != null;
    final height = icControlHeight(t, size);

    return Semantics(
      identifier: semanticsId,
      button: true,
      toggled: isPressed,
      enabled: enabled,
      label: label,
      child: NakedButton(
        enabled: enabled,
        tooltip: tooltip,
        onPressed: enabled ? () => onChanged!(!isPressed) : null,
        builder: (_, state, _) {
          final fill = !enabled
              ? (isPressed ? t.colors.accentSoft : t.colors.surface).withValues(
                  alpha: 0.5,
                )
              : isPressed
              ? t.colors.accentSoft
              : state.isPressed
              ? t.colors.overlaySelected
              : state.isHovered
              ? t.colors.overlayHover
              : t.colors.surface;
          final borderColor = !enabled
              ? t.colors.border.withValues(alpha: 0.45)
              : state.isFocused || isPressed
              ? t.colors.accent
              : state.isHovered
              ? t.colors.borderStrong
              : t.colors.border;
          final ink = !enabled
              ? t.colors.inkSubtle
              : isPressed
              ? t.colors.accent
              : t.colors.ink;
          return AnimatedScale(
            scale: !t.motion.isReduced && state.isPressed ? 0.97 : 1.0,
            duration: t.motion.micro,
            curve: t.motion.easeOut,
            child: AnimatedContainer(
              duration: t.motion.micro,
              curve: t.motion.easeOut,
              height: height,
              padding: EdgeInsets.symmetric(
                horizontal: size == IcControlSize.sm
                    ? t.space.p10
                    : t.space.p12,
              ),
              decoration: BoxDecoration(
                color: fill,
                borderRadius: BorderRadius.circular(t.radii.button),
                border: Border.all(
                  color: borderColor,
                  width: state.isFocused ? 1.5 : 1.0,
                ),
                boxShadow: state.isFocused ? t.focusRing : const [],
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                mainAxisAlignment: MainAxisAlignment.center,
                spacing: t.space.p6,
                children: [
                  if (icon != null && icon!.isNotEmpty)
                    IcIcon(name: icon!, size: 15, color: ink),
                  Text(
                    label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.controlLabel.copyWith(
                      color: ink,
                      fontWeight: isPressed ? FontWeight.w600 : FontWeight.w500,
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
