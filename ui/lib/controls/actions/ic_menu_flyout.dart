import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcMenuItem {
  const IcMenuItem({
    required this.id,
    required this.label,
    this.icon,
    this.shortcut,
    this.danger = false,
    this.dividerBefore = false,
    this.disabled = false,
    this.submenu = const [],
    this.onSelected,
  });

  final String id;
  final String label;
  final String? icon;
  final String? shortcut;
  final bool danger;
  final bool dividerBefore;
  final bool disabled;
  final List<IcMenuItem> submenu;
  final VoidCallback? onSelected;
}

final class IcMenuFlyout extends StatefulWidget {
  const IcMenuFlyout({
    super.key,
    required this.items,
    this.onSelected,
    this.minWidth = 200,
    this.maxWidth = 280,
  });

  final List<IcMenuItem> items;
  final ValueChanged<IcMenuItem>? onSelected;
  final double minWidth;
  final double maxWidth;

  @override
  State<IcMenuFlyout> createState() => _IcMenuFlyoutState();
}

final class _IcMenuFlyoutState extends State<IcMenuFlyout> {
  String? _openSubmenuId;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return ConstrainedBox(
      constraints: BoxConstraints(
        minWidth: widget.minWidth,
        maxWidth: widget.maxWidth,
      ),
      child: Container(
        padding: EdgeInsets.all(t.space.p4),
        decoration: BoxDecoration(
          color: t.brightness == Brightness.dark
              ? t.colors.surfaceElevated
              : t.colors.surface,
          borderRadius: BorderRadius.circular(t.radii.card),
          border: Border.all(color: t.colors.border),
          boxShadow: t.elevation.xl,
        ),
        child: IntrinsicWidth(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              for (final item in widget.items) ...[
                if (item.dividerBefore)
                  Container(
                    height: 1,
                    margin: EdgeInsets.symmetric(
                      vertical: t.space.p4,
                      horizontal: t.space.p6,
                    ),
                    color: t.colors.border,
                  ),
                _IcMenuRow(
                  item: item,
                  submenuOpen: _openSubmenuId == item.id,
                  onTap: () {
                    if (item.disabled) return;
                    if (item.submenu.isNotEmpty) {
                      setState(() {
                        _openSubmenuId = _openSubmenuId == item.id
                            ? null
                            : item.id;
                      });
                      return;
                    }
                    item.onSelected?.call();
                    widget.onSelected?.call(item);
                  },
                ),
                if (item.submenu.isNotEmpty && _openSubmenuId == item.id)
                  Padding(
                    padding: EdgeInsets.only(
                      left: t.space.p16,
                      top: t.space.p2,
                      bottom: t.space.p2,
                    ),
                    child: DecoratedBox(
                      decoration: BoxDecoration(
                        border: Border(
                          left: BorderSide(color: t.colors.border),
                        ),
                      ),
                      child: Padding(
                        padding: EdgeInsets.only(left: t.space.p4),
                        child: Column(
                          mainAxisSize: MainAxisSize.min,
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            for (final sub in item.submenu)
                              _IcMenuRow(
                                item: sub,
                                submenuOpen: false,
                                onTap: () {
                                  if (sub.disabled) return;
                                  sub.onSelected?.call();
                                  widget.onSelected?.call(sub);
                                },
                              ),
                          ],
                        ),
                      ),
                    ),
                  ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}

final class _IcMenuRow extends StatelessWidget {
  const _IcMenuRow({
    required this.item,
    required this.submenuOpen,
    required this.onTap,
  });

  final IcMenuItem item;
  final bool submenuOpen;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final enabled = !item.disabled;
    final fg = !enabled
        ? t.colors.inkSubtle
        : item.danger
        ? t.colors.fault
        : t.colors.ink;
    final iconColor = !enabled
        ? t.colors.inkSubtle
        : item.danger
        ? t.colors.fault
        : t.colors.inkMuted;

    return Semantics(
      button: true,
      enabled: enabled,
      label: item.label,
      child: NakedButton(
        enabled: enabled,
        onPressed: enabled ? onTap : null,
        builder: (_, state, _) {
          final active = (state.isHovered || submenuOpen) && enabled;
          final bg = active
              ? t.colors.overlayHover
              : const Color(0x00000000);
          return AnimatedContainer(
            duration: t.motion.micro,
            curve: t.motion.easeOut,
            height: t.densityTokens.controlHeightMd,
            padding: EdgeInsets.symmetric(horizontal: t.space.p8),
            decoration: BoxDecoration(
              color: bg,
              borderRadius: BorderRadius.circular(t.radii.sm),
              boxShadow: state.isFocused ? t.focusRing : const [],
            ),
            child: Row(
              spacing: t.space.p8,
              children: [
                if (item.icon != null && item.icon!.isNotEmpty)
                  IcIcon(name: item.icon!, size: 15, color: iconColor),
                Expanded(
                  child: Text(
                    item.label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.controlLabel.copyWith(
                      color: fg,
                      fontWeight: active ? FontWeight.w600 : FontWeight.w500,
                    ),
                  ),
                ),
                if (item.shortcut != null && item.shortcut!.isNotEmpty)
                  Text(
                    item.shortcut!,
                    style: t.type.keyCap.copyWith(
                      color: !enabled
                          ? t.colors.inkSubtle
                          : item.danger
                          ? t.colors.fault
                          : t.colors.inkMuted,
                    ),
                  ),
                if (item.submenu.isNotEmpty)
                  IcIcon(
                    name: 'caret-right',
                    size: 13,
                    color: enabled ? t.colors.inkMuted : t.colors.inkSubtle,
                  ),
              ],
            ),
          );
        },
      ),
    );
  }
}
