import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_progress_bar.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Hardware memory / VRAM residency meter bar (FigCraft v1.7 Page 12a).
final class IcMemoryMeter extends StatelessWidget {
  const IcMemoryMeter({
    super.key,
    required this.label,
    required this.usedGb,
    required this.totalGb,
    this.accent = 'primary',
    this.subtitle,
  });

  final String label;
  final double usedGb;
  final double totalGb;
  final String accent;
  final String? subtitle;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final safeTotal = totalGb <= 0 ? 1.0 : totalGb;
    final ratio = (usedGb / safeTotal).clamp(0.0, 1.0);
    final tone = switch (accent.toLowerCase()) {
      'done' || 'success' => IcStatusTone.done,
      'warning' || 'warn' => IcStatusTone.thinking,
      'danger' || 'error' => IcStatusTone.fault,
      _ => IcStatusTone.neutral,
    };

    return Container(
      padding: EdgeInsets.all(t.space.p10),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p6,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              Expanded(
                child: Text(
                  label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: t.type.bodyStrong.copyWith(fontSize: 12),
                ),
              ),
              if (subtitle != null && subtitle!.isNotEmpty)
                IcBadge(label: subtitle!, tone: tone),
              if (totalGb > 0)
                Text(
                  '${usedGb.toStringAsFixed(1)} / ${totalGb.toStringAsFixed(1)} GB',
                  style: t.type.codeInline.copyWith(
                    fontSize: 11,
                    color: t.colors.inkMuted,
                  ),
                ),
            ],
          ),
          if (totalGb > 0) IcProgressBar(value: ratio),
        ],
      ),
    );
  }
}
