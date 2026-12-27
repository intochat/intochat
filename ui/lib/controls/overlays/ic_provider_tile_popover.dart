import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_brand_avatar.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_app_tile.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcProviderTileItem {
  const IcProviderTileItem({
    required this.id,
    required this.name,
    required this.subtitle,
    this.brandAsset,
    this.icon,
    this.isIntoChat = false,
    this.selected = false,
  });

  final String id;
  final String name;
  final String subtitle;
  final String? brandAsset;
  final String? icon;
  final bool isIntoChat;
  final bool selected;
}

/// 3×2 Windows-Start-style AI Provider selector popover (UI Kit V8 Page 07b).
final class IcProviderTilePopover extends StatelessWidget {
  const IcProviderTilePopover({
    super.key,
    required this.providers,
    this.onSelect,
    this.footer,
  });

  final List<IcProviderTileItem> providers;
  final ValueChanged<String>? onSelect;
  final Widget? footer;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.surfaceElevated,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
        boxShadow: t.elevation.xl,
      ),
      child: LayoutBuilder(
        builder: (_, constraints) {
          final maxW = constraints.maxWidth.isFinite
              ? constraints.maxWidth
              : 600.0;
          final cols = maxW < 420 ? 2 : 3;
          final tileW = (maxW - t.space.p10 * (cols - 1)) / cols;

          return Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            spacing: t.space.p10,
            children: [
              Wrap(
                spacing: t.space.p10,
                runSpacing: t.space.p10,
                children: [
                  for (final p in providers)
                    SizedBox(
                      width: tileW > 0 ? tileW : 180,
                      child: NakedButton(
                        onPressed: onSelect != null
                            ? () => onSelect!(p.id)
                            : null,
                        builder: (_, state, _) => Container(
                          height: 60,
                          padding: EdgeInsets.all(t.space.p10),
                          decoration: BoxDecoration(
                            color: p.selected
                                ? t.colors.accentSoft
                                : state.isHovered
                                ? t.colors.overlayHover
                                : t.colors.recessed,
                            borderRadius: BorderRadius.circular(t.radii.button),
                            border: Border.all(
                              color: p.selected
                                  ? t.colors.accent
                                  : t.colors.border,
                            ),
                            boxShadow: state.isFocused ? t.focusRing : const [],
                          ),
                          child: Row(
                            spacing: t.space.p8,
                            children: [
                              if (p.isIntoChat)
                                const IcBrandAvatar(size: 32)
                              else if (p.brandAsset != null &&
                                  p.brandAsset!.isNotEmpty)
                                IcBrandIcon(assetId: p.brandAsset!, size: 32)
                              else
                                IcAppTile(icon: p.icon ?? 'cpu', size: 32),
                              Expanded(
                                child: Column(
                                  mainAxisAlignment: MainAxisAlignment.center,
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  spacing: 2,
                                  children: [
                                    Text(
                                      p.name,
                                      maxLines: 1,
                                      overflow: TextOverflow.ellipsis,
                                      style: t.type.bodyStrong.copyWith(
                                        fontSize: 12,
                                      ),
                                    ),
                                    Text(
                                      p.subtitle,
                                      maxLines: 1,
                                      overflow: TextOverflow.ellipsis,
                                      style: t.type.caption.copyWith(
                                        fontSize: 11,
                                        color: p.selected
                                            ? t.colors.accent
                                            : t.colors.inkMuted,
                                      ),
                                    ),
                                  ],
                                ),
                              ),
                            ],
                          ),
                        ),
                      ),
                    ),
                ],
              ),
              ?footer,
            ],
          );
        },
      ),
    );
  }
}
