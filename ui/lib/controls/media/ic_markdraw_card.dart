import 'package:flutter/widgets.dart';
import 'package:flutter_svg/flutter_svg.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcMarkdrawCard extends StatelessWidget {
  const IcMarkdrawCard({
    super.key,
    required this.diagramId,
    required this.revision,
    required this.svgMarkup,
    this.openAction,
  });

  final String diagramId;
  final String svgMarkup;
  final int revision;
  final Widget? openAction;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p8,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              IcIcon(name: 'pen-tool', size: 15, color: t.colors.accent),
              Expanded(child: Text(diagramId, style: t.type.controlLabel)),
              IcBadge(label: 'Rev #$revision'),
              ?openAction,
            ],
          ),
          Container(
            height: 120,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: t.colors.recessed,
              borderRadius: BorderRadius.circular(t.radii.button),
            ),
            child: svgMarkup.trim().startsWith('<svg')
                ? SvgPicture.string(svgMarkup, fit: BoxFit.contain)
                : Text('Markdraw diagram', style: t.type.caption),
          ),
        ],
      ),
    );
  }
}
