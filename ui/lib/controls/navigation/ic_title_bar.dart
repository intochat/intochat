import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_brand_avatar.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Desktop window title bar with IC| mark and window controls (UI Kit V8 Page 07a).
final class IcWindowTitleBar extends StatelessWidget {
  const IcWindowTitleBar({
    super.key,
    required this.title,
    this.subtitle,
    this.leading,
    this.onMinimize,
    this.onMaximize,
    this.onClose,
  });

  final String title;
  final String? subtitle;
  final Widget? leading;
  final VoidCallback? onMinimize;
  final VoidCallback? onMaximize;
  final VoidCallback? onClose;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);

    Widget winBtn(String icon, VoidCallback? onTap, {bool danger = false}) =>
        NakedButton(
          onPressed: onTap,
          builder: (_, state, _) => Container(
            width: 24,
            height: 24,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: state.isHovered
                  ? (danger ? t.colors.faultSoft : t.colors.overlayHover)
                  : const Color(0x00000000),
              borderRadius: BorderRadius.circular(t.radii.bar),
              boxShadow: state.isFocused ? t.focusRing : const [],
            ),
            child: IcIcon(
              name: icon,
              size: 13,
              color: state.isHovered
                  ? (danger ? t.colors.fault : t.colors.ink)
                  : t.colors.inkMuted,
            ),
          ),
        );

    return Container(
      height: 34,
      padding: EdgeInsets.symmetric(horizontal: t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.md),
        border: Border.all(color: t.colors.border),
      ),
      child: Row(
        spacing: t.space.p8,
        children: [
          leading ?? const IcBrandAvatar(size: 22),
          Expanded(
            child: Row(
              spacing: t.space.p6,
              children: [
                Flexible(
                  child: Text(
                    title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.bodyStrong,
                  ),
                ),
                if (subtitle != null && subtitle!.isNotEmpty)
                  Text(subtitle!, style: t.type.caption),
              ],
            ),
          ),
          if (onMinimize != null || onMaximize != null || onClose != null)
            Row(
              mainAxisSize: MainAxisSize.min,
              spacing: 4,
              children: [
                if (onMinimize != null) winBtn('minus', onMinimize),
                if (onMaximize != null) winBtn('square', onMaximize),
                if (onClose != null) winBtn('x', onClose, danger: true),
              ],
            ),
        ],
      ),
    );
  }
}
