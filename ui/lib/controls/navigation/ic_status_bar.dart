import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcStatusBar extends StatelessWidget {
  const IcStatusBar({
    super.key,
    required this.leading,
    required this.trailing,
    this.framed = false,
  });

  final List<Widget> leading;
  final List<Widget> trailing;
  final bool framed;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p12,
        vertical: t.space.p6,
      ),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: framed ? BorderRadius.circular(t.radii.md) : null,
        border: framed
            ? Border.all(color: t.colors.border)
            : Border(top: BorderSide(color: t.colors.border)),
      ),
      child: Row(
        spacing: t.space.p8,
        children: [
          Expanded(
            child: Wrap(
              spacing: t.space.p10,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: leading,
            ),
          ),
          Wrap(
            spacing: t.space.p10,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: trailing,
          ),
        ],
      ),
    );
  }
}
