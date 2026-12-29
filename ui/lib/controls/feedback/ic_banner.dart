import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/feedback/ic_live_status.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

typedef IcInfoBar = IcBanner;

/// 4-tone InfoBar / Banner (UI Kit V8 Page 06b).
final class IcBanner extends StatelessWidget {
  const IcBanner({
    super.key,
    required this.message,
    this.title,
    this.tone = IcStatusTone.accent,
    this.icon,
    this.action,
    this.onDismiss,
  });

  final String message;
  final String? title;
  final IcStatusTone tone;
  final String? icon;
  final Widget? action;
  final VoidCallback? onDismiss;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final (bg, fg, _) = t.colors.toneColors(tone);
    final borderColor = tone == IcStatusTone.neutral
        ? t.colors.borderStrong
        : fg;

    return IcLiveStatus(
      child: Container(
        padding: EdgeInsets.symmetric(
          horizontal: t.space.p12,
          vertical: t.space.p8,
        ),
        decoration: BoxDecoration(
          color: bg,
          borderRadius: BorderRadius.circular(t.radii.button),
          border: Border.all(color: borderColor),
        ),
        child: Row(
          spacing: t.space.p8,
          children: [
            if (icon != null && icon!.isNotEmpty)
              IcIcon(name: icon!, size: 15, color: fg)
            else
              Container(
                width: 8,
                height: 8,
                decoration: BoxDecoration(color: fg, shape: BoxShape.circle),
              ),
            Expanded(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                spacing: 2,
                children: [
                  if (title != null && title!.isNotEmpty)
                    Text(
                      title!,
                      style: t.type.bodyStrong.copyWith(
                        fontSize: 12,
                        color: fg,
                      ),
                    ),
                  Text(
                    message,
                    style: t.type.body.copyWith(
                      fontSize: 12,
                      color: t.colors.ink,
                    ),
                  ),
                ],
              ),
            ),
            ?action,
            if (onDismiss != null)
              NakedButton(
                onPressed: onDismiss,
                builder: (_, state, _) => IcIcon(
                  name: 'x',
                  size: 13,
                  color: state.isHovered ? t.colors.ink : t.colors.inkMuted,
                ),
              ),
          ],
        ),
      ),
    );
  }
}
