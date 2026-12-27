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

final class IcStatusPill extends StatelessWidget {
  const IcStatusPill({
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
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(t.radii.pill),
        border: Border.all(color: border),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        spacing: 6,
        children: [
          if (icon != null && icon!.isNotEmpty)
            IcIcon(name: icon!, size: 13, color: fg)
          else
            Container(
              width: 7,
              height: 7,
              decoration: BoxDecoration(color: fg, shape: BoxShape.circle),
            ),
          Flexible(
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: t.type.caption.copyWith(
                color: fg,
                fontWeight: FontWeight.w600,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

final class IcEmptyState extends StatelessWidget {
  const IcEmptyState({
    super.key,
    required this.title,
    this.body,
    this.actions = const [],
  });

  final String title;
  final String? body;
  final List<Widget> actions;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 440),
        child: Padding(
          padding: EdgeInsets.all(t.space.p24),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            spacing: t.space.p10,
            children: [
              Text(title, textAlign: TextAlign.center, style: t.type.h2),
              if (body != null && body!.isNotEmpty)
                Text(
                  body!,
                  textAlign: TextAlign.center,
                  style: t.type.bodyMuted,
                ),
              if (actions.isNotEmpty)
                Padding(
                  padding: EdgeInsets.only(top: t.space.p6),
                  child: Wrap(
                    spacing: t.space.p8,
                    runSpacing: t.space.p8,
                    alignment: WrapAlignment.center,
                    children: actions,
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }
}
