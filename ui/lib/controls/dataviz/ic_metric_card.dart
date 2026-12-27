import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcMetricCard extends StatelessWidget {
  const IcMetricCard({
    super.key,
    required this.label,
    required this.value,
    this.delta,
    this.deltaTone = 'neutral',
    this.icon,
  });

  final String label;
  final String value;
  final String deltaTone;
  final String? delta;
  final String? icon;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final tone = switch (deltaTone.toLowerCase()) {
      'done' || 'ok' || 'positive' => IcStatusTone.done,
      'error' || 'fault' || 'danger' => IcStatusTone.fault,
      'working' || 'warn' => IcStatusTone.thinking,
      'accent' => IcStatusTone.accent,
      _ => IcStatusTone.neutral,
    };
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
        spacing: t.space.p4,
        children: [
          Row(
            spacing: t.space.p6,
            children: [
              if (icon != null && icon!.isNotEmpty)
                IcIcon(name: icon!, size: 14, color: t.colors.accent),
              Expanded(
                child: Text(
                  label,
                  style: t.type.bodyStrong.copyWith(fontSize: 12),
                ),
              ),
            ],
          ),
          Text(
            value,
            style: t.type.codeInline.copyWith(
              fontSize: 12,
              color: tone == IcStatusTone.neutral
                  ? t.colors.inkMuted
                  : t.colors.toneColors(tone).$2,
            ),
          ),
          if (delta != null && delta!.isNotEmpty)
            IcBadge(label: delta!, tone: tone),
        ],
      ),
    );
  }
}
