import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcFilterChipBar extends StatelessWidget {
  const IcFilterChipBar({
    super.key,
    required this.chips,
    required this.onToggle,
    this.onClearAll,
  });

  final List<FilterChipItemUiModel> chips;
  final ValueChanged<String> onToggle;
  final VoidCallback? onClearAll;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Wrap(
      spacing: t.space.p8,
      runSpacing: t.space.p6,
      crossAxisAlignment: WrapCrossAlignment.center,
      children: [
        for (final chip in chips)
          NakedButton(
            onPressed: () => onToggle(chip.id),
            builder: (_, state, _) => Container(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p10,
                vertical: 4,
              ),
              decoration: BoxDecoration(
                color: chip.selected
                    ? t.colors.accentSoft
                    : state.isHovered
                    ? t.colors.overlayHover
                    : t.colors.recessed,
                borderRadius: BorderRadius.circular(t.radii.pill),
                border: Border.all(
                  color: chip.selected ? t.colors.accent : t.colors.border,
                ),
                boxShadow: state.isFocused ? t.focusRing : const [],
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                spacing: t.space.p4,
                children: [
                  if (chip.selected)
                    IcIcon(name: 'check', size: 12, color: t.colors.accent),
                  Text(
                    chip.count != null
                        ? '${chip.label} (${chip.count})'
                        : chip.label,
                    style: chip.selected
                        ? t.type.captionStrong.copyWith(
                            fontSize: 11,
                            color: t.colors.accent,
                          )
                        : t.type.caption.copyWith(
                            fontSize: 11,
                            color: t.colors.inkSecondary,
                          ),
                  ),
                ],
              ),
            ),
          ),
        if (onClearAll != null)
          NakedButton(
            onPressed: onClearAll,
            builder: (_, state, _) => Container(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p6,
                vertical: t.space.p4,
              ),
              decoration: BoxDecoration(
                borderRadius: BorderRadius.circular(t.radii.sm),
                boxShadow: state.isFocused ? t.focusRing : const [],
              ),
              child: Text(
                'Clear all',
                style: t.type.caption.copyWith(
                  fontSize: 11,
                  color: state.isHovered ? t.colors.ink : t.colors.inkMuted,
                ),
              ),
            ),
          ),
      ],
    );
  }
}
