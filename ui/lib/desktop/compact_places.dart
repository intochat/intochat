import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../src/generated/wire_models.dart' show DesktopWindowProjection;

/// The compact shell's five honest destinations. Each is a page, not a modal
/// pretending to be a tab.
enum CompactPlace { today, chat, active, apps, you }

final class CompactActivePage extends StatelessWidget {
  const CompactActivePage({
    super.key,
    required this.windows,
    required this.onFocus,
    required this.onClose,
    required this.onOpenStage,
    required this.onOpenChat,
  });

  final List<DesktopWindowProjection> windows;
  final ValueChanged<String> onFocus;
  final ValueChanged<DesktopWindowProjection> onClose;
  final VoidCallback onOpenStage;
  final VoidCallback onOpenChat;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return _Page(
      title: 'Active',
      subtitle: windows.isEmpty
          ? 'No open surfaces'
          : '${windows.length} open ${windows.length == 1 ? 'surface' : 'surfaces'}',
      child: windows.isEmpty
          ? _Empty(
              icon: LucideIcons.layers,
              title: 'Nothing is open',
              detail: 'Open a stage, a chat or an app and it will appear here.',
              action: 'Open stage',
              onPressed: onOpenStage,
            )
          : Column(
              children: [
                for (final window in windows)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 8),
                    child: InkWell(
                      onTap: () => onFocus(window.id),
                      borderRadius: BorderRadius.circular(12),
                      child: Container(
                        padding: const EdgeInsets.all(12),
                        decoration: BoxDecoration(
                          color: c.surfaceCard,
                          borderRadius: BorderRadius.circular(12),
                          border: Border.all(color: c.borderHairline),
                        ),
                        child: Row(
                          children: [
                            IcAppIcon(appId: window.appId, size: 30),
                            const SizedBox(width: 10),
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    window.title,
                                    maxLines: 1,
                                    overflow: TextOverflow.ellipsis,
                                    style: UiType.textStyle(
                                      13.5,
                                      weight: FontWeight.w700,
                                      color: c.textStrong,
                                    ),
                                  ),
                                  Text(
                                    window.isPinned ? 'Pinned' : 'Open',
                                    style: UiType.textStyle(
                                      11.5,
                                      color: c.textMuted,
                                    ),
                                  ),
                                ],
                              ),
                            ),
                            UiMixIconButton(
                              icon: LucideIcons.x,
                              tooltip: 'Close ${window.title}',
                              size: 30,
                              iconSize: 14,
                              onPressed: () => onClose(window),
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
    required this.onOpenStage,
  });

  final List<SmartAppTileSpec> apps;
  final ValueChanged<String> onOpenApp;
  final VoidCallback onOpenStage;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return _Page(
      title: 'Apps',
      subtitle: '${apps.length} installed',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            padding: const EdgeInsets.all(12),
            decoration: BoxDecoration(
              color: c.accentTint,
              borderRadius: BorderRadius.circular(12),
              border: Border.all(color: c.accent.withValues(alpha: .35)),
            ),
            child: Row(
              children: [
                const UiTag(
                  'Stage',
                  tone: UiNodeTone.accent,
                  icon: LucideIcons.layoutPanelLeft,
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: Text(
                    'The workspace where you and Ino share a canvas.',
                    maxLines: 2,
                    style: UiType.textStyle(11.5, color: c.textBody),
                  ),
                ),
                const SizedBox(width: 6),
                UiMixButton.preset(
                  label: 'Open',
                  style: UiMixButtonStyle.primary,
                  compact: true,
                  onPressed: onOpenStage,
                ),
              ],
            ),
          ),
          const SizedBox(height: 12),
          if (apps.isEmpty)
            _Empty(
              icon: LucideIcons.layoutGrid,
              title: 'No apps installed',
              detail: 'Open Settings to connect a workspace or install an app.',
              action: 'Open settings',
              onPressed: () {},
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
                return InkWell(
                  onTap: () => onOpenApp(app.id),
                  borderRadius: BorderRadius.circular(12),
                  child: Container(
                    padding: const EdgeInsets.all(8),
                    decoration: BoxDecoration(
                      color: c.surfaceCard,
                      borderRadius: BorderRadius.circular(12),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: Column(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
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
                            11.5,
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

final class CompactYouPage extends StatelessWidget {
  const CompactYouPage({
    super.key,
    required this.profileMenu,
    required this.onOpenSettings,
    required this.onOpenTheme,
    required this.onOpenApps,
    required this.onOpenStage,
    required this.onOpenPalette,
    required this.onOpenChat,
  });

  final Widget? profileMenu;
  final VoidCallback onOpenSettings;
  final VoidCallback onOpenTheme;
  final VoidCallback onOpenApps;
  final VoidCallback onOpenStage;
  final VoidCallback onOpenPalette;
  final VoidCallback onOpenChat;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return _Page(
      title: 'You',
      subtitle: 'Profile, settings and the shape of the OS',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (profileMenu != null)
            Padding(
              padding: const EdgeInsets.only(bottom: 12),
              child: Align(alignment: Alignment.centerLeft, child: profileMenu),
            ),
          _Row(
            icon: LucideIcons.settings,
            title: 'Settings',
            detail: 'Models, connections, keys and workspace',
            onTap: onOpenSettings,
          ),
          _Row(
            icon: LucideIcons.slidersHorizontal,
            title: 'Appearance',
            detail: 'Theme, colour, size and motion',
            onTap: onOpenTheme,
          ),
          _Row(
            icon: LucideIcons.layoutGrid,
            title: 'All apps',
            detail: 'Install and open workspace surfaces',
            onTap: onOpenApps,
          ),
          _Row(
            icon: LucideIcons.command,
            title: 'Command palette',
            detail: 'Search, ask Ino or jump to a surface',
            onTap: onOpenPalette,
          ),
          const SizedBox(height: 10),
          Container(
            padding: const EdgeInsets.all(14),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(14),
              border: Border.all(color: c.borderHairline),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Row(
                  children: [
                    const UiTag(
                      'Ino',
                      tone: UiNodeTone.done,
                      icon: LucideIcons.sparkles,
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        'A collaborative OS for people and agents.',
                        style: UiType.textStyle(11.5, color: c.textMuted),
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 10),
                UiMixButton.preset(
                  label: 'Talk to Ino',
                  style: UiMixButtonStyle.primary,
                  iconData: LucideIcons.messageSquare,
                  fullWidth: true,
                  onPressed: onOpenChat,
                ),
                const SizedBox(height: 6),
                UiMixButton.preset(
                  label: 'Open stage',
                  style: UiMixButtonStyle.secondary,
                  iconData: LucideIcons.layoutPanelLeft,
                  fullWidth: true,
                  onPressed: onOpenStage,
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

final class _Page extends StatelessWidget {
  const _Page({
    required this.title,
    required this.subtitle,
    required this.child,
  });

  final String title;
  final String subtitle;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ColoredBox(
      color: c.surfacePage,
      child: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(16, 18, 16, 24),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text(
              title,
              style: UiType.displayStyle(
                30,
                weight: FontWeight.w800,
                color: c.textStrong,
              ),
            ),
            const SizedBox(height: 2),
            Text(subtitle, style: UiType.textStyle(12, color: c.textMuted)),
            const SizedBox(height: 16),
            child,
          ],
        ),
      ),
    );
  }
}

final class _Row extends StatelessWidget {
  const _Row({
    required this.icon,
    required this.title,
    required this.detail,
    required this.onTap,
  });

  final IconData icon;
  final String title;
  final String detail;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: InkWell(
        onTap: onTap,
        borderRadius: BorderRadius.circular(12),
        child: Container(
          padding: const EdgeInsets.all(12),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(12),
            border: Border.all(color: c.borderHairline),
          ),
          child: Row(
            children: [
              Icon(icon, size: 17, color: c.accent),
              const SizedBox(width: 10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      title,
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                    Text(
                      detail,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(11.5, color: c.textMuted),
                    ),
                  ],
                ),
              ),
              Icon(LucideIcons.chevronRight, size: 15, color: c.textMuted),
            ],
          ),
        ),
      ),
    );
  }
}

final class _Empty extends StatelessWidget {
  const _Empty({
    required this.icon,
    required this.title,
    required this.detail,
    required this.action,
    required this.onPressed,
  });

  final IconData icon;
  final String title;
  final String detail;
  final String action;
  final VoidCallback onPressed;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      padding: const EdgeInsets.all(20),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(14),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        children: [
          Icon(icon, size: 28, color: c.textMuted),
          const SizedBox(height: 10),
          Text(
            title,
            style: UiType.textStyle(
              14,
              weight: FontWeight.w700,
              color: c.textStrong,
            ),
          ),
          const SizedBox(height: 4),
          Text(
            detail,
            textAlign: TextAlign.center,
            style: UiType.textStyle(12, color: c.textMuted),
          ),
          const SizedBox(height: 12),
          UiMixButton.preset(
            label: action,
            style: UiMixButtonStyle.secondary,
            compact: true,
            onPressed: onPressed,
          ),
        ],
      ),
    );
  }
}
