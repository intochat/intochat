import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcPopover extends StatelessWidget {
  const IcPopover({
    super.key,
    required this.anchor,
    required this.content,
    this.title,
    this.open = false,
    this.onDismiss,
  });

  final Widget anchor;
  final Widget content;
  final String? title;
  final bool open;
  final VoidCallback? onDismiss;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final surfaceBg = t.brightness == Brightness.dark
        ? t.colors.surfaceElevated
        : t.colors.surface;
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
              color: surfaceBg,
              borderRadius: BorderRadius.circular(t.radii.button),
              border: Border.all(color: t.colors.border),
              boxShadow: t.elevation.md,
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: t.space.p8,
              children: [
                if ((title != null && title!.isNotEmpty) || onDismiss != null)
                  Row(
                    spacing: t.space.p8,
                    children: [
                      if (title != null && title!.isNotEmpty)
                        Expanded(
                          child: Text(
                            title!,
                            style: t.type.bodyStrong.copyWith(fontSize: 12),
                          ),
                        )
                      else
                        const Spacer(),
                      if (onDismiss != null)
                        IcIconButton(
                          icon: 'x',
                          tooltip: 'Dismiss',
                          size: 22,
                          onPressed: onDismiss,
                        ),
                    ],
                  ),
                content,
              ],
            ),
          ),
      ],
    );
  }
}
