import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcTimePicker extends StatelessWidget {
  const IcTimePicker({
    super.key,
    this.label,
    this.value,
    this.presets = const ['09:00', '14:00', '18:00'],
    this.onSelected,
  });

  final String? label;
  final String? value;
  final List<String> presets;
  final ValueChanged<String>? onSelected;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final heading = label != null && label!.isNotEmpty ? label! : 'TimePicker';

    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        spacing: t.space.p8,
        children: [
          Text(heading, style: t.type.bodyStrong.copyWith(fontSize: 12)),
          Text(
            value ?? '--:--',
            style: t.type.codeBlock.copyWith(
              fontSize: 16,
              fontWeight: FontWeight.w600,
              color: t.colors.accent,
            ),
          ),
          Wrap(
            spacing: t.space.p6,
            runSpacing: t.space.p6,
            children: [
              for (final slot in presets)
                NakedButton(
                  onPressed: onSelected != null
                      ? () => onSelected!(slot)
                      : null,
                  builder: (_, state, _) {
                    final selected = slot == value;
                    return Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 8,
                        vertical: 3,
                      ),
                      decoration: BoxDecoration(
                        color: selected
                            ? t.colors.accentSoft
                            : state.isHovered
                            ? t.colors.overlayHover
                            : t.colors.surface,
                        borderRadius: BorderRadius.circular(t.radii.sm),
                        border: Border.all(
                          color: selected ? t.colors.accent : t.colors.border,
                        ),
                        boxShadow: state.isFocused ? t.focusRing : const [],
                      ),
                      child: Text(
                        slot,
                        style: t.type.keyCap.copyWith(
                          color: selected ? t.colors.accent : t.colors.inkMuted,
                        ),
                      ),
                    );
                  },
                ),
            ],
          ),
        ],
      ),
    );
  }
}
