import 'package:flutter/widgets.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_brand_avatar.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/theme/ic_app_tile.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

@immutable
final class IcQuickLaunchTile {
  const IcQuickLaunchTile({
    required this.id,
    required this.label,
    this.icon = 'box',
    this.brandAsset,
    this.isIntoChat = false,
  });

  final String id;
  final String label;
  final String icon;
  final String? brandAsset;
  final bool isIntoChat;
}

/// 320px System Tray Quick Launch Flyout (UI Kit V8 Page 07b).
final class IcSystemTrayFlyout extends StatelessWidget {
  const IcSystemTrayFlyout({
    super.key,
    required this.tiles,
    this.title = 'IntoChat OS · Quick Launch',
    this.statusLabel = 'IntoChat Auto',
    this.onLaunch,
    this.onOpenHelp,
    this.onOpenSettings,
    this.onQuit,
    this.width = 300,
  });

  final List<IcQuickLaunchTile> tiles;
  final String title;
  final String statusLabel;
  final ValueChanged<String>? onLaunch;
  final VoidCallback? onOpenHelp;
  final VoidCallback? onOpenSettings;
  final VoidCallback? onQuit;
  final double width;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return ConstrainedBox(
      constraints: BoxConstraints(maxWidth: width),
      child: Container(
        padding: EdgeInsets.all(t.space.p14),
        decoration: BoxDecoration(
          color: t.colors.surfaceElevated,
          borderRadius: BorderRadius.circular(t.radii.card),
          border: Border.all(color: t.colors.border),
          boxShadow: t.elevation.xl,
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: t.space.p10,
          children: [
            Text(title, style: t.type.bodyStrong),
            Wrap(
              spacing: t.space.p8,
              runSpacing: t.space.p8,
              children: [
                for (final tile in tiles)
                  SizedBox(
                    width: 60,
                    child: NakedButton(
                      onPressed: onLaunch != null
                          ? () => onLaunch!(tile.id)
                          : null,
                      builder: (_, state, _) => Container(
                        padding: const EdgeInsets.symmetric(vertical: 4),
                        decoration: BoxDecoration(
                          color: state.isHovered
                              ? t.colors.overlayHover
                              : const Color(0x00000000),
                          borderRadius: BorderRadius.circular(t.radii.md),
                          boxShadow: state.isFocused ? t.focusRing : const [],
                        ),
                        child: Column(
                          mainAxisSize: MainAxisSize.min,
                          spacing: 4,
                          children: [
                            if (tile.isIntoChat)
                              const IcBrandAvatar(size: 32)
                            else
                              IcAppTile(
                                brandAsset: tile.brandAsset,
                                icon: tile.icon,
                                size: 32,
                              ),
                            Text(
                              tile.label,
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              textAlign: TextAlign.center,
                              style: t.type.caption.copyWith(fontSize: 11),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
              ],
            ),
            Container(height: 1, color: t.colors.border),
            Row(
              children: [
                Expanded(
                  child: IcStatusPill(
                    label: statusLabel,
                    tone: IcStatusTone.done,
                    style: IcStatusStyle.compact,
                  ),
                ),
                if (onOpenHelp != null)
                  NakedButton(
                    onPressed: onOpenHelp,
                    builder: (_, state, _) => Text(
                      'Help',
                      style: t.type.caption.copyWith(
                        color: state.isHovered
                            ? t.colors.ink
                            : t.colors.inkMuted,
                      ),
                    ),
                  ),
                if (onOpenHelp != null &&
                    (onOpenSettings != null || onQuit != null))
                  Padding(
                    padding: const EdgeInsets.symmetric(horizontal: 4),
                    child: Text('·', style: t.type.caption),
                  ),
                if (onOpenSettings != null)
                  NakedButton(
                    onPressed: onOpenSettings,
                    builder: (_, state, _) => Text(
                      'Settings',
                      style: t.type.caption.copyWith(
                        color: state.isHovered
                            ? t.colors.ink
                            : t.colors.inkMuted,
                      ),
                    ),
                  ),
                if (onOpenSettings != null && onQuit != null)
                  Padding(
                    padding: const EdgeInsets.symmetric(horizontal: 4),
                    child: Text('·', style: t.type.caption),
                  ),
                if (onQuit != null)
                  NakedButton(
                    onPressed: onQuit,
                    builder: (_, state, _) => Text(
                      'Quit',
                      style: t.type.caption.copyWith(
                        color: state.isHovered
                            ? t.colors.fault
                            : t.colors.inkMuted,
                      ),
                    ),
                  ),
              ],
            ),
          ],
        ),
      ),
    );
  }
}
