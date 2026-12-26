import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../src/theme/colors/ui_colors.dart';
import '../src/theme/mix/ui_theme.dart';
import '../src/theme/tokens/ui_tokens.dart';

class LiveDesktopDock extends StatelessWidget {
  const LiveDesktopDock({super.key, required this.onOpenApp});

  final void Function(String appId) onOpenApp;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    const items = [
      ('ino', 'IntoChat', LucideIcons.messageSquare),
      ('codebase', 'Codebase', LucideIcons.code2),
      ('settings', 'Settings', LucideIcons.settings),
    ];
    return Container(
      key: const ValueKey('live-desktop-dock'),
      height: tokens.osDockSlot + tokens.p8,
      padding: EdgeInsets.symmetric(horizontal: tokens.p12),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        border: Border(top: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          for (final (appId, label, icon) in items)
            Padding(
              padding: EdgeInsets.symmetric(horizontal: tokens.p4),
              child: TextButton.icon(
                key: ValueKey('live-dock-$appId'),
                onPressed: () => onOpenApp(appId),
                icon: Icon(icon, size: 15, color: c.textStrong),
                label: Text(
                  label,
                  style: UiType.textStyle(12, color: c.textStrong),
                ),
              ),
            ),
        ],
      ),
    );
  }
}

class LiveDesktopFocusTabBar extends StatelessWidget {
  const LiveDesktopFocusTabBar({
    super.key,
    required this.entries,
    required this.activeId,
    required this.onFocus,
  });

  final List<(String id, String title)> entries;
  final String? activeId;
  final void Function(String id) onFocus;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      key: const ValueKey('live-desktop-focus-bar'),
      height: tokens.osBarHeight,
      padding: EdgeInsets.symmetric(horizontal: tokens.p8),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        border: Border(bottom: BorderSide(color: c.borderHairline)),
      ),
      child: Row(
        children: [
          for (final (id, title) in entries)
            Padding(
              padding: EdgeInsets.only(right: tokens.p4),
              child: TextButton(
                onPressed: () => onFocus(id),
                child: Text(
                  title,
                  style: UiType.textStyle(
                    12,
                    weight: id == activeId ? FontWeight.w600 : FontWeight.w500,
                    color: id == activeId ? c.accent : c.textMuted,
                  ),
                ),
              ),
            ),
        ],
      ),
    );
  }
}

class LiveDesktopWindowTitleBar extends StatelessWidget {
  const LiveDesktopWindowTitleBar({
    super.key,
    required this.title,
    required this.onDrag,
    required this.onMinimize,
    required this.onMaximize,
    required this.onClose,
  });

  final String title;
  final void Function(DragUpdateDetails details) onDrag;
  final VoidCallback onMinimize;
  final VoidCallback onMaximize;
  final VoidCallback onClose;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return GestureDetector(
      onPanUpdate: onDrag,
      child: Container(
        height: tokens.titleBarHeight,
        padding: EdgeInsets.symmetric(horizontal: tokens.p10),
        decoration: BoxDecoration(
          color: c.surfaceSunk,
          border: Border(bottom: BorderSide(color: c.borderHairline)),
        ),
        child: Row(
          children: [
            Expanded(
              child: Text(
                title,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
            ),
            _btn(LucideIcons.minus, onMinimize, c),
            _btn(LucideIcons.square, onMaximize, c),
            _btn(LucideIcons.x, onClose, c),
          ],
        ),
      ),
    );
  }

  Widget _btn(IconData icon, VoidCallback onTap, UiColors c) => InkWell(
    onTap: onTap,
    child: Padding(
      padding: const EdgeInsets.all(4),
      child: Icon(icon, size: 13, color: c.textMuted),
    ),
  );
}
