import 'dart:ui';

import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcShellNavItem {
  const IcShellNavItem({
    required this.id,
    required this.label,
    this.icon,
    this.danger = false,
  });

  final String id;
  final String label;
  final String? icon;
  final bool danger;
}

/// v8.1 Signature Desktop Shell — Frosted Vellum + 3px IC| Caret + Opaque Sheet (Page 07a).
final class IcAppShell extends StatelessWidget {
  const IcAppShell({
    super.key,
    required this.navItems,
    required this.body,
    this.selectedId,
    this.onSelectNav,
    this.pinnedFooter,
    this.inoPillLabel,
    this.onInoPillPressed,
    this.sidebarWidth = 180,
    this.frosted = false,
  });

  final List<IcShellNavItem> navItems;
  final Widget body;
  final String? selectedId;
  final ValueChanged<String>? onSelectNav;
  final Widget? pinnedFooter;
  final String? inoPillLabel;
  final VoidCallback? onInoPillPressed;
  final double sidebarWidth;
  final bool frosted;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);

    final sidebar = Container(
      width: sidebarWidth,
      padding: EdgeInsets.all(t.space.p10),
      decoration: BoxDecoration(
        color: t.colors.vellumSidebar,
        borderRadius: BorderRadius.circular(t.radii.shellPane),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p4,
        children: [
          for (final item in navItems)
            NakedButton(
              onPressed: onSelectNav != null
                  ? () => onSelectNav!(item.id)
                  : null,
              builder: (_, state, _) {
                final active = item.id == selectedId;
                return Container(
                  padding: EdgeInsets.fromLTRB(
                    active ? 6 : 10,
                    5,
                    8,
                    5,
                  ),
                  decoration: BoxDecoration(
                    color: active
                        ? t.colors.surface
                        : state.isHovered
                        ? t.colors.overlayHover
                        : const Color(0x00000000),
                    borderRadius: BorderRadius.circular(t.radii.md),
                    border: active ? Border.all(color: t.colors.border) : null,
                    boxShadow: state.isFocused ? t.focusRing : const [],
                  ),
                  child: Row(
                    spacing: t.space.p6,
                    children: [
                      if (active)
                        Container(
                          width: 3,
                          height: 14,
                          decoration: BoxDecoration(
                            color: item.danger
                                ? t.colors.fault
                                : t.colors.accent,
                            borderRadius: BorderRadius.circular(2),
                          ),
                        ),
                      if (item.icon != null && item.icon!.isNotEmpty)
                        IcIcon(
                          name: item.icon!,
                          size: 14,
                          color: item.danger
                              ? t.colors.fault
                              : active
                              ? t.colors.ink
                              : t.colors.inkMuted,
                        ),
                      Expanded(
                        child: Text(
                          item.label,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: t.type.caption.copyWith(
                            fontWeight: active
                                ? FontWeight.w600
                                : FontWeight.w400,
                            color: item.danger
                                ? t.colors.fault
                                : active
                                ? t.colors.ink
                                : t.colors.inkMuted,
                          ),
                        ),
                      ),
                    ],
                  ),
                );
              },
            ),
          if (pinnedFooter != null) ...[
            SizedBox(height: t.space.p4),
            pinnedFooter!,
          ],
        ],
      ),
    );

    final sheet = Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.canvas,
        borderRadius: BorderRadius.circular(t.radii.shellPane),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p8,
        children: [
          body,
          if (inoPillLabel != null && inoPillLabel!.isNotEmpty)
            NakedButton(
              onPressed: onInoPillPressed,
              builder: (_, state, _) => Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 5,
                ),
                decoration: BoxDecoration(
                  color: t.colors.vellumPill,
                  borderRadius: BorderRadius.circular(t.radii.pill),
                  border: Border.all(
                    color: state.isFocused
                        ? t.colors.accent
                        : t.colors.borderStrong,
                  ),
                  boxShadow: state.isFocused ? t.focusRing : const [],
                ),
                child: Text(
                  '✦ $inoPillLabel',
                  style: t.type.caption.copyWith(color: t.colors.inkMuted),
                ),
              ),
            ),
        ],
      ),
    );

    final shell = Container(
      padding: EdgeInsets.all(t.space.p8),
      decoration: BoxDecoration(
        color: t.colors.vellum,
        borderRadius: BorderRadius.circular(t.radii.shellWindow),
        border: Border.all(color: t.colors.borderSpecular2),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        spacing: t.space.p8,
        children: [
          sidebar,
          Expanded(child: sheet),
        ],
      ),
    );

    if (!frosted) return shell;
    return ClipRRect(
      borderRadius: BorderRadius.circular(t.radii.shellWindow),
      child: BackdropFilter(
        filter: ImageFilter.blur(sigmaX: t.blur.shell, sigmaY: t.blur.shell),
        child: shell,
      ),
    );
  }
}

/// v8.1 Signature Mobile Shell with bottom Frosted Vellum pill dock (Page 07a / Page 20).
final class IcMobileShell extends StatelessWidget {
  const IcMobileShell({
    super.key,
    this.title = 'IC| Mobile',
    required this.body,
    this.dockLabel = 'Ino · Dock',
    this.onDockPressed,
    this.trailing,
  });

  final String title;
  final Widget body;
  final String dockLabel;
  final VoidCallback? onDockPressed;
  final Widget? trailing;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: const EdgeInsets.all(4),
      decoration: BoxDecoration(
        color: t.colors.surfaceInk,
        borderRadius: BorderRadius.circular(18),
      ),
      child: Container(
        padding: EdgeInsets.all(t.space.p10),
        decoration: BoxDecoration(
          color: t.colors.canvas,
          borderRadius: BorderRadius.circular(14),
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: t.space.p10,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(
                    title,
                    style: t.type.bodyStrong.copyWith(fontSize: 12),
                  ),
                ),
                ?trailing,
              ],
            ),
            body,
            NakedButton(
              onPressed: onDockPressed,
              builder: (_, state, _) => Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 5,
                ),
                alignment: Alignment.center,
                decoration: BoxDecoration(
                  color: t.colors.vellumPill,
                  borderRadius: BorderRadius.circular(t.radii.pill),
                  border: Border.all(
                    color: state.isFocused ? t.colors.accent : t.colors.border,
                  ),
                  boxShadow: state.isFocused ? t.focusRing : const [],
                ),
                child: Text(
                  dockLabel,
                  style: t.type.caption.copyWith(color: t.colors.inkMuted),
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
