import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcSettingRow extends StatelessWidget {
  const IcSettingRow({
    super.key,
    required this.title,
    required this.control,
    this.description,
    this.icon,
  });

  final String title;
  final Widget control;
  final String? description;
  final String? icon;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return LayoutBuilder(
      builder: (_, constraints) {
        final maxW = constraints.maxWidth.isFinite
            ? constraints.maxWidth
            : 720.0;
        final controlMaxW = math.max(120.0, math.min(300.0, maxW * 0.45));
        final textBlock = Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          spacing: 2,
          children: [
            Text(title, style: t.type.controlLabel),
            if (description != null && description!.isNotEmpty)
              Text(description!, style: t.type.caption),
          ],
        );

        return Container(
          padding: EdgeInsets.symmetric(vertical: t.space.p10),
          decoration: BoxDecoration(
            border: Border(bottom: BorderSide(color: t.colors.border)),
          ),
          child: maxW < 420
              ? Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  spacing: t.space.p8,
                  children: [
                    Row(
                      spacing: t.space.p8,
                      children: [
                        if (icon != null && icon!.isNotEmpty)
                          IcIcon(
                            name: icon!,
                            size: 16,
                            color: t.colors.inkMuted,
                          ),
                        Expanded(child: textBlock),
                      ],
                    ),
                    ConstrainedBox(
                      constraints: BoxConstraints(maxWidth: maxW),
                      child: control,
                    ),
                  ],
                )
              : Row(
                  crossAxisAlignment: CrossAxisAlignment.center,
                  spacing: t.space.p14,
                  children: [
                    if (icon != null && icon!.isNotEmpty)
                      IcIcon(name: icon!, size: 16, color: t.colors.inkMuted),
                    Expanded(child: textBlock),
                    ConstrainedBox(
                      constraints: BoxConstraints(maxWidth: controlMaxW),
                      child: control,
                    ),
                  ],
                ),
        );
      },
    );
  }
}

final class IcBanner extends StatelessWidget {
  const IcBanner({
    super.key,
    required this.message,
    this.title,
    this.tone = IcStatusTone.accent,
    this.action,
  });

  final String message;
  final String? title;
  final IcStatusTone tone;
  final Widget? action;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final (bg, fg, border) = t.colors.toneColors(tone);
    final iconName = switch (tone) {
      IcStatusTone.fault => 'triangle-alert',
      IcStatusTone.thinking => 'hand',
      IcStatusTone.done => 'check',
      _ => 'info',
    };
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: border),
      ),
      child: Row(
        spacing: t.space.p10,
        children: [
          IcIcon(name: iconName, size: 16, color: fg),
          Expanded(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: 2,
              children: [
                if (title != null && title!.isNotEmpty)
                  Text(title!, style: t.type.controlLabel.copyWith(color: fg)),
                Text(
                  message,
                  style: t.type.bodyMuted.copyWith(color: t.colors.ink),
                ),
              ],
            ),
          ),
          ?action,
        ],
      ),
    );
  }
}
