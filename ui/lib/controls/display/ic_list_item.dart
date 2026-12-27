import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_app_tile.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status.dart';

final class IcListItem extends StatelessWidget {
  const IcListItem({
    super.key,
    required this.title,
    this.subtitle,
    this.icon,
    this.brandAsset,
    this.trailingBadge,
    this.trailingTone = IcStatusTone.neutral,
    this.selected = false,
    this.onPressed,
    this.semanticsId,
  });

  final String title;
  final String? subtitle;
  final String? icon;
  final String? brandAsset;
  final String? trailingBadge;
  final IcStatusTone trailingTone;
  final bool selected;
  final VoidCallback? onPressed;
  final String? semanticsId;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return NakedButton(
      onPressed: onPressed,
      semanticLabel: semanticsId ?? title,
      builder: (_, state, _) => Container(
        padding: EdgeInsets.symmetric(
          horizontal: t.space.p10,
          vertical: t.space.p8,
        ),
        decoration: BoxDecoration(
          color: selected
              ? t.colors.surface
              : state.isHovered
              ? t.colors.surface.withValues(alpha: 0.65)
              : const Color(0x00000000),
          borderRadius: BorderRadius.circular(t.radii.card),
          border: Border.all(
            color: selected ? t.colors.borderStrong : const Color(0x00000000),
          ),
        ),
        child: Row(
          spacing: t.space.p10,
          children: [
            if (brandAsset != null || icon != null)
              IcAppTile(brandAsset: brandAsset, icon: icon ?? 'box', size: 32),
            Expanded(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                spacing: 2,
                children: [
                  Text(
                    title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.controlLabel.copyWith(
                      fontWeight: selected ? FontWeight.w600 : FontWeight.w500,
                    ),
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
            if (trailingBadge != null && trailingBadge!.isNotEmpty)
              IcBadge(label: trailingBadge!, tone: trailingTone),
          ],
        ),
      ),
    );
  }
}
