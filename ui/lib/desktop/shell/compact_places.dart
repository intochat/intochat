import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../bar/sovereign_control_center_popover.dart';

part 'compact_places_views.dart';
part 'compact_places_cards.dart';

enum CompactPlace { today, chat, active, apps, you }

final class CompactActivePage extends StatelessWidget {
  const CompactActivePage({
    super.key,
    required this.windows,
    required this.onFocus,
    required this.onClose,
    required this.onOpenChat,
  });

  final List<DesktopWindowProjection> windows;
  final ValueChanged<String> onFocus;
  final ValueChanged<DesktopWindowProjection> onClose;
  final VoidCallback onOpenChat;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return _Page(
      title: 'Active',
      subtitle: windows.isEmpty
          ? 'No open surfaces'
          : '${windows.length} open ${windows.length == 1 ? 'surface' : 'surfaces'}',
      child: windows.isEmpty
          ? _Empty(
              icon: LucideIcons.layers,
              title: 'Nothing is open',
              detail: 'Open a chat or an app and it will appear here.',
              action: 'Open chat',
              onPressed: onOpenChat,
            )
          : Column(
              children: [
                for (var i = 0; i < windows.length; i++)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 8),
                    child: InkWell(
                      onTap: () => onFocus(windows[i].id),
                      borderRadius: BorderRadius.circular(tokens.card),
                      child: Container(
                        padding: const EdgeInsets.all(12),
                        decoration: BoxDecoration(
                          color: c.surfaceCard,
                          borderRadius: BorderRadius.circular(tokens.card),
                          border: Border.all(
                            color: i == 0 ? c.accentBorder : c.borderHairline,
                            width: i == 0 ? 1.5 : 1.0,
                          ),
                          boxShadow: i == 0 ? UiShadows.sm(c) : null,
                        ),
                        child: Row(
                          children: [
                            IcAppIcon(appId: windows[i].appId, size: 32),
                            const SizedBox(width: 12),
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    windows[i].title,
                                    maxLines: 1,
                                    overflow: TextOverflow.ellipsis,
                                    style: UiType.textStyle(
                                      14,
                                      weight: FontWeight.w600,
                                      color: c.textStrong,
                                    ),
                                  ),
                                  const SizedBox(height: 2),
                                  Text(
                                    windows[i].isPinned
                                        ? 'Pinned · ${i == 0 ? 'Focused' : 'Open'}'
                                        : (i == 0 ? 'Focused' : 'Open'),
                                    style: UiType.textStyle(
                                      12,
                                      color: i == 0 ? c.accent : c.textMuted,
                                    ),
                                  ),
                                ],
                              ),
                            ),
                            UiMixIconButton(
                              icon: LucideIcons.x,
                              tooltip: 'Close ${windows[i].title}',
                              size: 44,
                              iconSize: 16,
                              onPressed: () => onClose(windows[i]),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
                const SizedBox(height: 8),
                UiMixButton.preset(
                  label: 'Open a chat',
                  style: UiMixButtonStyle.secondary,
                  iconData: LucideIcons.messageSquare,
                  compact: true,
                  onPressed: onOpenChat,
                ),
              ],
            ),
    );
  }
}

final class CompactAppsPage extends StatelessWidget {
  const CompactAppsPage({
    super.key,
    required this.apps,
    required this.onOpenApp,
  });

  final List<SmartAppTileSpec> apps;
  final ValueChanged<String> onOpenApp;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return _Page(
      title: 'Apps',
      subtitle: '${apps.length} installed',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (apps.isEmpty)
            _Empty(
              icon: LucideIcons.layoutGrid,
              title: 'No apps installed',
              detail: 'Open Settings to connect a workspace or install an app.',
              action: 'Open settings',
              onPressed: () => onOpenApp('settings'),
            )
          else
            GridView.builder(
              shrinkWrap: true,
              physics: const NeverScrollableScrollPhysics(),
              gridDelegate: const SliverGridDelegateWithFixedCrossAxisCount(
                crossAxisCount: 3,
                mainAxisSpacing: 10,
                crossAxisSpacing: 10,
                childAspectRatio: .86,
              ),
              itemCount: apps.length,
              itemBuilder: (context, index) {
                final app = apps[index];
                final isGroup =
                    CreativeStudioFolderCatalog.isCreativeStudioGroup(app.id);
                return InkWell(
                  onTap: () => onOpenApp(app.id),
                  borderRadius: BorderRadius.circular(tokens.card),
                  child: Container(
                    padding: const EdgeInsets.all(8),
                    decoration: BoxDecoration(
                      color: c.surfaceCard,
                      borderRadius: BorderRadius.circular(tokens.card),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: Column(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        if (isGroup)
                          const IcAppFolderBadge(size: 36)
                        else
                          IcAppIcon(
                            appId: app.id,
                            icon: app.icon,
                            accentHex: app.accentHex,
                            size: 34,
                          ),
                        const SizedBox(height: 8),
                        Text(
                          app.name,
                          maxLines: 2,
                          overflow: TextOverflow.ellipsis,
                          textAlign: TextAlign.center,
                          style: UiType.textStyle(
                            12,
                            weight: FontWeight.w600,
                            color: c.textStrong,
                          ),
                        ),
                      ],
                    ),
                  ),
                );
              },
            ),
        ],
      ),
    );
  }
}

