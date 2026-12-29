import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcTabItem {
  const IcTabItem({
    required this.id,
    required this.label,
    this.icon,
    this.badge,
  });

  final String id;
  final String label;
  final String? icon;
  final String? badge;
}

final class IcTabs extends StatelessWidget {
  const IcTabs({
    super.key,
    required this.items,
    required this.selectedId,
    required this.onSelect,
    this.semanticsId,
  });

  final List<IcTabItem> items;
  final String? selectedId;
  final ValueChanged<String> onSelect;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Semantics(
      identifier: semanticsId,
      child: Container(
        padding: const EdgeInsets.all(3),
        decoration: BoxDecoration(
          color: t.colors.recessed,
          borderRadius: BorderRadius.circular(t.radii.md),
          border: Border.all(color: t.colors.border),
        ),
        child: Wrap(
          spacing: 4,
          runSpacing: 4,
          children: [
            for (final item in items)
              NakedButton(
                onPressed: () => onSelect(item.id),
                builder: (_, state, _) {
                  final active = item.id == selectedId;
                  return AnimatedContainer(
                    duration: t.motion.micro,
                    padding: EdgeInsets.symmetric(
                      horizontal: t.space.p12,
                      vertical: t.space.p6,
                    ),
                    decoration: BoxDecoration(
                      color: active
                          ? t.colors.surface
                          : state.isHovered
                          ? t.colors.overlayHover
                          : const Color(0x00000000),
                      borderRadius: BorderRadius.circular(t.radii.sm),
                      border: active
                          ? Border.all(color: t.colors.border)
                          : null,
                      boxShadow: state.isFocused ? t.focusRing : const [],
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      spacing: t.space.p6,
                      children: [
                        if (item.icon != null && item.icon!.isNotEmpty)
                          IcIcon(
                            name: item.icon!,
                            size: 14,
                            color: active ? t.colors.accent : t.colors.inkMuted,
                          ),
                        Text(
                          item.label,
                          style: t.type.controlLabel.copyWith(
                            color: active ? t.colors.ink : t.colors.inkMuted,
                          ),
                        ),
                        if (item.badge != null && item.badge!.isNotEmpty)
                          IcBadge(
                            label: item.badge!,
                            tone: active
                                ? IcStatusTone.accent
                                : IcStatusTone.neutral,
                          ),
                      ],
                    ),
                  );
                },
              ),
          ],
        ),
      ),
    );
  }
}
