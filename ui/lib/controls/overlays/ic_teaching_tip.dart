import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// Recessed educational TeachingTip / HoverCard (UI Kit V8 Page 06b).
final class IcTeachingTip extends StatelessWidget {
  const IcTeachingTip({
    super.key,
    required this.title,
    this.body,
    this.action,
    this.onDismiss,
  });

  final String title;
  final String? body;
  final Widget? action;
  final VoidCallback? onDismiss;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p14,
        vertical: t.space.p10,
      ),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        spacing: t.space.p4,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              Expanded(
                child: Text(
                  title,
                  style: t.type.bodyStrong.copyWith(fontSize: 13),
                ),
              ),
              if (onDismiss != null)
                IcIconButton(
                  icon: 'x',
                  tooltip: 'Dismiss tip',
                  size: 22,
                  onPressed: onDismiss,
                ),
            ],
          ),
          if (body != null && body!.isNotEmpty)
            Text(body!, style: t.type.caption),
          ?action,
        ],
      ),
    );
  }
}
