import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

Color _hexToColor(String hex, Color fallback) {
  final clean = hex.trim().replaceFirst('#', '');
  if (clean.length == 6) {
    final v = int.tryParse('FF$clean', radix: 16);
    if (v != null) return Color(v);
  }
  return fallback;
}

final class IcColorPicker extends StatelessWidget {
  const IcColorPicker({
    super.key,
    this.label,
    this.valueHex,
    this.swatches = const [
      '#1F5EFF',
      '#12A150',
      '#E8A317',
      '#DC2626',
      '#A78BFA',
      '#C2410C',
    ],
    this.opacityPercent = 100,
    this.onSelected,
  });

  final String? label;
  final String? valueHex;
  final List<String> swatches;
  final int opacityPercent;
  final ValueChanged<String>? onSelected;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final heading = label != null && label!.isNotEmpty ? label! : 'ColorPicker';
    final activeHex = (valueHex ?? swatches.firstOrNull ?? '#1F5EFF')
        .toUpperCase();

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
          Wrap(
            spacing: t.space.p6,
            runSpacing: t.space.p6,
            children: [
              for (final hex in swatches)
                NakedButton(
                  onPressed: onSelected != null ? () => onSelected!(hex) : null,
                  builder: (_, state, _) {
                    final selected = hex.toUpperCase() == activeHex;
                    final color = _hexToColor(hex, t.colors.accent);
                    return Container(
                      width: 20,
                      height: 20,
                      decoration: BoxDecoration(
                        color: color,
                        shape: BoxShape.circle,
                        border: selected
                            ? Border.all(color: t.colors.ink, width: 2.0)
                            : state.isHovered
                            ? Border.all(
                                color: t.colors.borderStrong,
                                width: 1.5,
                              )
                            : null,
                        boxShadow: state.isFocused ? t.focusRing : const [],
                      ),
                    );
                  },
                ),
            ],
          ),
          Text(
            '$activeHex · $opacityPercent%',
            style: t.type.codeInline.copyWith(
              fontSize: 11,
              color: t.colors.inkSecondary,
            ),
          ),
        ],
      ),
    );
  }
}
