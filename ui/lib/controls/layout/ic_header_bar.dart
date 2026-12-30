import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_heading.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

/// 52px conversation & window header bar (DESIGN.md §4.2).
final class IcHeaderBar extends StatelessWidget {
  const IcHeaderBar({
    super.key,
    required this.title,
    this.subtitle,
    this.actions = const [],
  });

  final String title;
  final String? subtitle;
  final List<Widget> actions;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      height: 52,
      padding: EdgeInsets.symmetric(horizontal: t.space.p20),
      decoration: BoxDecoration(
        color: t.colors.canvas,
        border: Border(bottom: BorderSide(color: t.colors.border)),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.center,
        spacing: t.space.p12,
        children: [
          Expanded(
            child: Column(
              mainAxisAlignment: MainAxisAlignment.center,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                IcHeading(
                  text: title,
                  level: 1,
                  style: t.type.h3,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                ),
                if (subtitle != null && subtitle!.isNotEmpty)
                  Text(
                    subtitle!,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.caption,
                  ),
              ],
            ),
          ),
          if (actions.isNotEmpty)
            Row(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.center,
              spacing: t.space.p8,
              children: actions,
            ),
        ],
      ),
    );
  }
}
