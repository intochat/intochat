import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcVideoCard extends StatelessWidget {
  const IcVideoCard({
    super.key,
    required this.src,
    this.title,
    this.posterUri,
    this.durationLabel,
    this.onOpenInFilmCraft,
  });

  final String src;
  final String? title, posterUri, durationLabel;
  final VoidCallback? onOpenInFilmCraft;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.recessed,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Row(
        spacing: t.space.p10,
        children: [
          IcIcon(name: 'video', size: 22, color: t.colors.accent),
          Expanded(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: 2,
              children: [
                Text(title ?? src, style: t.type.bodyStrong),
                if (durationLabel != null && durationLabel!.isNotEmpty)
                  IcBadge(label: durationLabel!, tone: IcStatusTone.neutral),
              ],
            ),
          ),
          if (onOpenInFilmCraft != null)
            IcButton(
              label: 'Open in FilmCraft',
              icon: 'external-link',
              size: IcControlSize.sm,
              tone: IcButtonTone.secondary,
              onPressed: onOpenInFilmCraft,
            ),
        ],
      ),
    );
  }
}
