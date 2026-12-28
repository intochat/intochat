import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

enum IcStatusStyle { tinted, outlined, compact }

final class IcStatusPill extends StatelessWidget {
  const IcStatusPill({
    super.key,
    required this.label,
    this.tone = IcStatusTone.neutral,
    this.style = IcStatusStyle.tinted,
    this.icon,
  });

  final String label;
  final IcStatusTone tone;
  final IcStatusStyle style;
  final String? icon;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final (bg, fg, _) = t.colors.toneColors(tone);

    final row = Row(
      mainAxisSize: MainAxisSize.min,
      spacing: style == IcStatusStyle.compact ? 5 : 6,
      children: [
        if (icon != null && icon!.isNotEmpty)
          IcIcon(name: icon!, size: 12, color: fg)
        else
          Container(
            width: 6,
            height: 6,
            decoration: BoxDecoration(color: fg, shape: BoxShape.circle),
          ),
        Flexible(
          child: Text(
            label,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: t.type.codeInline.copyWith(
              fontSize: 11,
              color: t.colors.ink,
            ),
          ),
        ),
      ],
    );

    if (style == IcStatusStyle.compact) return row;

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
      decoration: BoxDecoration(
        color: style == IcStatusStyle.tinted ? bg : const Color(0x00000000),
        borderRadius: BorderRadius.circular(t.radii.pill),
        border: style == IcStatusStyle.outlined
            ? Border.all(
                color: tone == IcStatusTone.neutral
                    ? t.colors.borderStrong
                    : fg,
              )
            : null,
      ),
      child: row,
    );
  }
}
