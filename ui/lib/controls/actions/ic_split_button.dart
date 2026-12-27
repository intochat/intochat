import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_menu_anchor.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_menu_flyout.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcSplitButton extends StatelessWidget {
  const IcSplitButton({
    super.key,
    required this.label,
    required this.onPressed,
    required this.items,
    this.onSelected,
    this.icon,
    this.tone = IcButtonTone.secondary,
    this.size = IcControlSize.md,
    this.loading = false,
    this.semanticsId,
  });

  final String label;
  final VoidCallback? onPressed;
  final List<IcMenuItem> items;
  final ValueChanged<IcMenuItem>? onSelected;
  final String? icon, semanticsId;
  final IcButtonTone tone;
  final IcControlSize size;
  final bool loading;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final enabled = onPressed != null && !loading;
    final menuEnabled = items.isNotEmpty && !loading;
    final height = icControlHeight(t, size);
    final base = t.colors.buttonSurface(
      tone,
      hovered: false,
      pressed: false,
      enabled: enabled || menuEnabled,
    );
    final dividerColor =
        tone == IcButtonTone.primary || tone == IcButtonTone.dangerPrimary
        ? base.ink.withValues(alpha: 0.28)
        : t.colors.border;

    return IcMenuAnchor(
      items: items,
      onSelected: onSelected,
      builder: (_, isOpen, toggle) => Container(
        height: height,
        decoration: BoxDecoration(
          color: base.fill,
          borderRadius: BorderRadius.circular(t.radii.button),
          border: base.border != null ? Border.all(color: base.border!) : null,
        ),
        clipBehavior: Clip.antiAlias,
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Semantics(
              identifier: semanticsId,
              button: true,
              enabled: enabled,
              label: label,
              child: NakedButton(
                enabled: enabled,
                onPressed: onPressed,
                builder: (_, state, _) {
                  final s = t.colors.buttonSurface(
                    tone,
                    hovered: state.isHovered,
                    pressed: state.isPressed,
                    enabled: enabled,
                  );
                  return AnimatedContainer(
                    duration: t.motion.micro,
                    height: height,
                    padding: EdgeInsets.symmetric(horizontal: t.space.p10),
                    color: s.fill,
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      spacing: t.space.p6,
                      children: [
                        if (icon != null && icon!.isNotEmpty)
                          IcIcon(name: icon!, size: 15, color: s.ink),
                        Text(
                          loading ? 'Working…' : label,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: t.type.controlLabel.copyWith(color: s.ink),
                        ),
                      ],
                    ),
                  );
                },
              ),
            ),
            Container(width: 1, height: height, color: dividerColor),
            NakedButton(
              enabled: menuEnabled,
              onPressed: menuEnabled ? toggle : null,
              semanticLabel: '$label menu',
              builder: (_, state, _) {
                final s = t.colors.buttonSurface(
                  tone,
                  hovered: state.isHovered || isOpen,
                  pressed: state.isPressed,
                  enabled: menuEnabled,
                );
                return AnimatedContainer(
                  duration: t.motion.micro,
                  width: height,
                  height: height,
                  alignment: Alignment.center,
                  color: s.fill,
                  child: IcIcon(name: 'caret-down', size: 13, color: s.ink),
                );
              },
            ),
          ],
        ),
      ),
    );
  }
}
