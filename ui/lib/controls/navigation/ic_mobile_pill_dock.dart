import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Signature v8.1 Frosted Vellum Mobile Pill Dock (R=28) with 16x3px active caret.
final class IcMobilePillDock extends StatelessWidget {
  const IcMobilePillDock({super.key, required this.items, this.onSelectItem});

  final List<NavItemUiModel> items;
  final ValueChanged<NavItemUiModel>? onSelectItem;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final dockItems = items.take(5).toList();
    return Container(
      height: 54,
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p10,
        vertical: t.space.p6,
      ),
      decoration: BoxDecoration(
        color: t.colors.vellumPill,
        borderRadius: BorderRadius.circular(t.radii.pill),
        border: Border.all(color: t.colors.borderSpecular),
        boxShadow: t.elevation.md,
      ),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.spaceEvenly,
        children: [
          for (final item in dockItems)
            NakedButton(
              semanticLabel: 'nav:${item.id}',
              onPressed: onSelectItem != null
                  ? () => onSelectItem!(item)
                  : null,
              builder: (_, _, _) => Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 12,
                  vertical: 4,
                ),
                decoration: BoxDecoration(
                  color: item.selected
                      ? t.colors.accentSoft
                      : const Color(0x00000000),
                  borderRadius: BorderRadius.circular(t.radii.card),
                ),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  spacing: 3,
                  children: [
                    IcIcon(
                      name: item.icon,
                      size: 18,
                      color: item.danger
                          ? t.colors.fault
                          : item.selected
                          ? t.colors.accent
                          : t.colors.inkMuted,
                    ),
                    if (item.selected)
                      Container(
                        width: 16,
                        height: 3,
                        decoration: BoxDecoration(
                          color: item.danger ? t.colors.fault : t.colors.accent,
                          borderRadius: BorderRadius.circular(t.radii.bar),
                        ),
                      ),
                  ],
                ),
              ),
            ),
        ],
      ),
    );
  }
}
