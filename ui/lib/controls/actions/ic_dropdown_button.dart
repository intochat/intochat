import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_menu_anchor.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_menu_flyout.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcDropDownButton extends StatelessWidget {
  const IcDropDownButton({
    super.key,
    required this.label,
    required this.items,
    this.onSelected,
    this.icon,
    this.tone = IcButtonTone.secondary,
    this.size = IcControlSize.md,
    this.enabled = true,
    this.semanticsId,
  });

  final String label;
  final List<IcMenuItem> items;
  final ValueChanged<IcMenuItem>? onSelected;
  final String? icon, semanticsId;
  final IcButtonTone tone;
  final IcControlSize size;
  final bool enabled;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final isEnabled = enabled && items.isNotEmpty;
    final height = icControlHeight(t, size);

    return IcMenuAnchor(
      items: items,
      onSelected: onSelected,
      builder: (_, isOpen, toggle) => Semantics(
        identifier: semanticsId,
        button: true,
        enabled: isEnabled,
        label: label,
        child: NakedButton(
          enabled: isEnabled,
          onPressed: isEnabled ? toggle : null,
          builder: (_, state, _) {
            final surface = t.colors.buttonSurface(
              tone,
              hovered: state.isHovered || isOpen,
              pressed: state.isPressed,
              enabled: isEnabled,
            );
            final border = state.isFocused
                ? Border.all(color: t.colors.accent, width: 1.5)
                : surface.border != null
                ? Border.all(color: surface.border!)
                : null;
            return AnimatedScale(
              scale: !t.motion.isReduced && state.isPressed ? 0.97 : 1.0,
              duration: t.motion.micro,
              curve: t.motion.easeOut,
              child: AnimatedContainer(
                duration: t.motion.micro,
                curve: t.motion.easeOut,
                height: height,
                padding: EdgeInsets.symmetric(horizontal: t.space.p10),
                decoration: BoxDecoration(
                  color: surface.fill,
                  borderRadius: BorderRadius.circular(t.radii.button),
                  border: border,
                  boxShadow: state.isFocused ? t.focusRing : const [],
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  spacing: t.space.p6,
                  children: [
                    if (icon != null && icon!.isNotEmpty)
                      IcIcon(name: icon!, size: 15, color: surface.ink),
                    Text(
                      label,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.controlLabel.copyWith(color: surface.ink),
                    ),
                    IcIcon(name: 'caret-down', size: 13, color: surface.ink),
                  ],
                ),
              ),
            );
          },
        ),
      ),
    );
  }
}
