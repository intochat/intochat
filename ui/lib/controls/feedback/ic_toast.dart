import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/feedback/ic_live_status.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Toast notification with optional Undo action & 4000ms countdown bar (UI Kit V8 Page 06b).
final class IcToast extends StatelessWidget {
  const IcToast({
    super.key,
    required this.message,
    this.tone = IcStatusTone.done,
    this.icon,
    this.actionLabel,
    this.onAction,
    this.onDismiss,
    this.progress,
  });

  final String message;
  final IcStatusTone tone;
  final String? icon;
  final String? actionLabel;
  final VoidCallback? onAction;
  final VoidCallback? onDismiss;
  final double? progress;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final (_, fg, _) = t.colors.toneColors(tone);

    return IcLiveStatus(
      child: Container(
        decoration: BoxDecoration(
          color: t.colors.surface,
          borderRadius: BorderRadius.circular(t.radii.card),
          border: Border.all(color: t.colors.border),
          boxShadow: t.elevation.md,
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(14, 12, 14, 8),
              child: Row(
                spacing: t.space.p8,
                children: [
                  IcIcon(
                    name: (icon != null && icon!.isNotEmpty)
                        ? icon!
                        : IcIcon.statusIconForTone(tone),
                    size: 14,
                    color: fg,
                  ),
                  Expanded(
                    child: Text(
                      message,
                      style: t.type.bodyStrong.copyWith(fontSize: 12),
                    ),
                  ),
                  if (actionLabel != null && actionLabel!.isNotEmpty)
                    NakedButton(
                      onPressed: onAction,
                      builder: (_, state, _) => Text(
                        actionLabel!,
                        style: t.type.bodyStrong.copyWith(
                          fontSize: 12,
                          color: state.isHovered
                              ? t.colors.accentHover
                              : t.colors.accent,
                        ),
                      ),
                    ),
                  if (onDismiss != null)
                    NakedButton(
                      onPressed: onDismiss,
                      builder: (_, state, _) => IcIcon(
                        name: 'x',
                        size: 13,
                        color: state.isHovered
                            ? t.colors.ink
                            : t.colors.inkMuted,
                      ),
                    ),
                ],
              ),
            ),
            if (progress != null)
              Padding(
                padding: const EdgeInsets.fromLTRB(14, 0, 14, 4),
                child: ClipRRect(
                  borderRadius: BorderRadius.circular(t.radii.bar),
                  child: Container(
                    height: 3,
                    color: t.colors.recessed,
                    alignment: Alignment.centerLeft,
                    child: FractionallySizedBox(
                      widthFactor: progress!.clamp(0.0, 1.0),
                      child: Container(height: 3, color: t.colors.accent),
                    ),
                  ),
                ),
              ),
          ],
        ),
      ),
    );
  }
}
