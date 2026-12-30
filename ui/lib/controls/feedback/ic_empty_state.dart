import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_heading.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcEmptyState extends StatelessWidget {
  const IcEmptyState({
    super.key,
    required this.title,
    this.body,
    this.icon,
    this.leading,
    this.actions = const [],
    this.framed = true,
  });

  final String title;
  final String? body;
  final String? icon;
  final Widget? leading;
  final List<Widget> actions;
  final bool framed;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final inner = Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.center,
      spacing: framed ? t.space.p6 : t.space.p10,
      children: [
        if (leading != null)
          leading!
        else if (icon != null && icon!.isNotEmpty)
          Container(
            width: 36,
            height: 36,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: t.colors.surface,
              borderRadius: BorderRadius.circular(t.radii.button),
              border: Border.all(color: t.colors.border),
            ),
            child: IcIcon(name: icon!, size: 18, color: t.colors.inkMuted),
          ),
        IcHeading(
          text: title,
          level: framed ? 3 : 1,
          textAlign: TextAlign.center,
          style: framed ? t.type.bodyStrong : t.type.h1,
        ),
        if (body != null && body!.isNotEmpty)
          Text(
            body!,
            textAlign: TextAlign.center,
            style: framed ? t.type.caption : t.type.bodyMuted,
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
    );

    if (!framed) {
      return Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 620),
          child: Padding(padding: EdgeInsets.all(t.space.p24), child: inner),
        ),
      );
    }

    return Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 520),
        child: Container(
          width: double.infinity,
          padding: EdgeInsets.all(t.space.p16),
          decoration: BoxDecoration(
            color: t.colors.recessed,
            borderRadius: BorderRadius.circular(t.radii.card),
            border: Border.all(color: t.colors.border),
          ),
          child: inner,
        ),
      ),
    );
  }
}
