import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcBadge extends StatelessWidget {
  const IcBadge({
    super.key,
    required this.label,
    this.tone = IcStatusTone.neutral,
    this.icon,
  });

  final String label;
  final IcStatusTone tone;
  final String? icon;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final (bg, fg, border) = t.colors.toneColors(tone);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(t.radii.pill),
        border: Border.all(color: border),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        spacing: 5,
        children: [
          if (icon != null && icon!.isNotEmpty)
            IcIcon(name: icon!, size: 12, color: fg),
          Text(label, style: t.type.caption.copyWith(color: fg)),
        ],
      ),
    );
  }
}

/// Notification dot or numeric count pill (UI Kit V8 Page 06a).
final class IcInfoBadge extends StatelessWidget {
  const IcInfoBadge({
    super.key,
    this.count,
    this.maxCount = 99,
    this.label,
    this.tone = IcStatusTone.accent,
  });

  final int? count;
  final int maxCount;
  final String? label;
  final IcStatusTone tone;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final fill = switch (tone) {
      IcStatusTone.fault => t.colors.destructiveBtn,
      IcStatusTone.done => t.colors.done,
      IcStatusTone.thinking => t.colors.thinking,
      IcStatusTone.neutral => t.colors.inkMuted,
      IcStatusTone.accent => t.colors.accent,
    };

    if (label == null && count == null) {
      return Container(
        width: 8,
        height: 8,
        decoration: BoxDecoration(color: fill, shape: BoxShape.circle),
      );
    }

    final text = label ?? (count! > maxCount ? '$maxCount+' : '$count');
    return Container(
      constraints: const BoxConstraints(minWidth: 20, minHeight: 20),
      padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: fill,
        borderRadius: BorderRadius.circular(t.radii.pill),
      ),
      child: Text(
        text,
        style: t.type.keyCap.copyWith(
          fontSize: 11,
          color: t.colors.contrastWell,
        ),
      ),
    );
  }
}
