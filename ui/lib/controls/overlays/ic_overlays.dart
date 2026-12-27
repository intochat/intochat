import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status.dart';

final class IcModalOverlay extends StatelessWidget {
  const IcModalOverlay({
    super.key,
    required this.title,
    required this.content,
    this.width = 520,
    this.secureCaptureGuard = false,
    this.onClose,
  });

  final String title;
  final Widget content;
  final double width;
  final bool secureCaptureGuard;
  final VoidCallback? onClose;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.all(t.space.p16),
      decoration: BoxDecoration(
        color: t.colors.scrim,
        borderRadius: BorderRadius.circular(t.radii.card),
      ),
      child: Center(
        child: ConstrainedBox(
          constraints: BoxConstraints(maxWidth: width),
          child: Container(
            padding: EdgeInsets.all(t.space.p16),
            decoration: BoxDecoration(
              color: t.colors.surface,
              borderRadius: BorderRadius.circular(t.radii.card),
              border: Border.all(color: t.colors.borderStrong),
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p12,
              children: [
                Row(
                  spacing: t.space.p8,
                  children: [
                    Expanded(child: Text(title, style: t.type.h3)),
                    if (secureCaptureGuard)
                      const IcBadge(
                        label: 'Capture Guard',
                        icon: 'shield-check',
                        tone: IcStatusTone.accent,
                      ),
                    if (onClose != null)
                      IcIconButton(
                        icon: 'x',
                        tooltip: 'Close',
                        size: 26,
                        onPressed: onClose,
                      ),
                  ],
                ),
                content,
              ],
            ),
          ),
        ),
      ),
    );
  }
}

final class IcDrawer extends StatelessWidget {
  const IcDrawer({
    super.key,
    required this.title,
    required this.content,
    this.width = 380,
    this.onClose,
  });

  final String title;
  final Widget content;
  final double width;
  final VoidCallback? onClose;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Align(
      alignment: Alignment.centerRight,
      child: ConstrainedBox(
        constraints: BoxConstraints(maxWidth: width),
        child: Container(
          padding: EdgeInsets.all(t.space.p16),
          decoration: BoxDecoration(
            color: t.colors.surface,
            borderRadius: BorderRadius.circular(t.radii.card),
            border: Border.all(color: t.colors.borderStrong),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            spacing: t.space.p12,
            children: [
              Row(
                spacing: t.space.p8,
                children: [
                  Expanded(child: Text(title, style: t.type.h3)),
                  if (onClose != null)
                    IcIconButton(
                      icon: 'x',
                      tooltip: 'Close drawer',
                      size: 26,
                      onPressed: onClose,
                    ),
                ],
              ),
              content,
            ],
          ),
        ),
      ),
    );
  }
}

final class IcPopover extends StatelessWidget {
  const IcPopover({
    super.key,
    required this.anchor,
    required this.content,
    this.open = false,
    this.onDismiss,
  });

  final Widget anchor, content;
  final bool open;
  final VoidCallback? onDismiss;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: t.space.p6,
      children: [
        anchor,
        if (open)
          Container(
            padding: EdgeInsets.all(t.space.p12),
            decoration: BoxDecoration(
              color: t.colors.surface,
              borderRadius: BorderRadius.circular(t.radii.card),
              border: Border.all(color: t.colors.borderStrong),
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p8,
              children: [
                if (onDismiss != null)
                  Align(
                    alignment: Alignment.centerRight,
                    child: IcIconButton(
                      icon: 'x',
                      tooltip: 'Dismiss',
                      size: 22,
                      onPressed: onDismiss,
                    ),
                  ),
                content,
              ],
            ),
          ),
      ],
    );
  }
}
