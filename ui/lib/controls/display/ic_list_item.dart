import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_app_tile.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';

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
    this.compact = false,
    this.caretIndicator = false,
    this.onTrailingAction,
    this.trailingActionIcon,
    this.trailingActionTooltip,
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
  final bool compact;
  final bool caretIndicator;
  final VoidCallback? onTrailingAction;
  final String? trailingActionIcon;
  final String? trailingActionTooltip;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return NakedButton(
      onPressed: onPressed,
      semanticLabel: semanticsId ?? title,
      builder: (_, state, _) => Container(
        padding: EdgeInsets.symmetric(
          horizontal: compact ? t.space.p8 : t.space.p10,
          vertical: compact ? t.space.p6 : t.space.p8,
        ),
        decoration: BoxDecoration(
          color: selected
              ? (caretIndicator ? t.colors.accentSoft : t.colors.surface)
              : state.isHovered
              ? t.colors.overlayHover
              : const Color(0x00000000),
          borderRadius: BorderRadius.circular(
            compact ? t.radii.md : t.radii.card,
          ),
          border: Border.all(
            color: selected && !caretIndicator
                ? t.colors.borderStrong
                : const Color(0x00000000),
          ),
        ),
        child: Row(
          spacing: compact ? t.space.p8 : t.space.p10,
          children: [
            if (caretIndicator && selected)
              Container(
                width: 3,
                height: 16,
                decoration: BoxDecoration(
                  color: t.colors.accent,
                  borderRadius: BorderRadius.circular(t.radii.bar),
                ),
              ),
            if (brandAsset != null)
              IcAppTile(
                brandAsset: brandAsset,
                icon: icon ?? 'box',
                size: compact ? 22 : 32,
              )
            else if (icon != null)
              compact
                  ? IcIcon(
                      name: icon!,
                      size: 15,
                      color: selected ? t.colors.accent : t.colors.inkMuted,
                    )
                  : IcAppTile(icon: icon!, size: 32),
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
                      color: selected && caretIndicator
                          ? t.colors.accent
                          : t.colors.ink,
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
            if (onTrailingAction != null &&
                (state.isHovered || selected) &&
                trailingActionIcon != null)
              IcIconButton(
                icon: trailingActionIcon!,
                tooltip: trailingActionTooltip ?? '',
                size: 22,
                onPressed: onTrailingAction,
              ),
          ],
        ),
      ),
    );
  }
}
