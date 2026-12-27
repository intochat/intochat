import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcCommandBar extends StatelessWidget {
  const IcCommandBar({
    super.key,
    required this.primary,
    this.secondary = const [],
    this.onOverflow,
  });

  final List<Widget> primary;
  final List<Widget> secondary;
  final VoidCallback? onOverflow;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.symmetric(
        horizontal: t.space.p10,
        vertical: t.space.p4,
      ),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.button),
        border: Border.all(color: t.colors.border),
      ),
      child: Row(
        spacing: t.space.p8,
        children: [
          Expanded(
            child: Wrap(
              spacing: t.space.p6,
              runSpacing: t.space.p6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: primary,
            ),
          ),
          if (secondary.isNotEmpty) ...[
            Container(width: 1, height: 18, color: t.colors.border),
            Wrap(
              spacing: t.space.p6,
              runSpacing: t.space.p6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: secondary,
            ),
          ],
          if (onOverflow != null)
            IcIconButton(
              icon: 'dots-three',
              tooltip: 'More commands',
              onPressed: onOverflow,
            ),
        ],
      ),
    );
  }
}
