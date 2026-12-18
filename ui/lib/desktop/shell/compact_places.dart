import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../bar/sovereign_control_center_popover.dart';

/// The compact shell's five honest destinations. Each is a page, not a modal
/// pretending to be a tab.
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

final class CompactYouPage extends StatelessWidget {
  const CompactYouPage({
    super.key,
    required this.profileMenu,
    required this.onOpenSettings,
    required this.onOpenTheme,
    required this.onOpenApps,
    required this.onOpenPalette,
    required this.onOpenChat,
    this.sovereignHardware,
  });

  final Widget? profileMenu;
  final VoidCallback onOpenSettings;
  final VoidCallback onOpenTheme;
  final VoidCallback onOpenApps;
  final VoidCallback onOpenPalette;
  final VoidCallback onOpenChat;
  final SovereignHardwareController? sovereignHardware;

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
          if (sovereignHardware case final SovereignHardwareController hw)
            ListenableBuilder(
              listenable: hw,
              builder: (context, _) {
                if (!hw.isAvailable) return const SizedBox.shrink();
                final snap = hw.snapshot;
                return Padding(
                  padding: const EdgeInsets.only(bottom: 12),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Container(
                        key: const ValueKey('compact-you-phone-radio-card'),
                        padding: const EdgeInsets.all(12),
                        margin: const EdgeInsets.only(bottom: 10),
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
                                Icon(
                                  LucideIcons.shieldCheck,
                                  size: 15,
                                  color: c.accent,
                                ),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: Text(
                                    'Compute · ${snap.computeTierBadgeLabel}',
                                    key: const ValueKey(
                                      'compact-you-compute-tier-label',
                                    ),
                                    style: UiType.textStyle(
                                      12.5,
                                      weight: FontWeight.w700,
                                      color: c.textStrong,
                                    ),
                                  ),
                                ),
                              ],
                            ),
                            const SizedBox(height: 8),
                            Wrap(
                              spacing: 8,
                              runSpacing: 8,
                              children: [
                                FilterChip(
                                  key: const ValueKey(
                                    'compact-you-airplane-toggle',
                                  ),
                                  label: const Text('Airplane Mode'),
                                  selected: snap.airplaneMode,
                                  onSelected: hw.setAirplaneMode,
                                ),
                                FilterChip(
                                  key: const ValueKey('compact-you-5g-toggle'),
                                  label: Text(
                                    snap.cellularRadioTech ?? '5G Cellular',
                                  ),
                                  selected:
                                      !snap.airplaneMode &&
                                      snap.cellularDataConnected,
                                  onSelected: snap.airplaneMode
                                      ? null
                                      : hw.setCellularData,
                                ),
                              ],
                            ),
                          ],
                        ),
                      ),
                      Container(
                        key: const ValueKey(
                          'compact-you-sovereign-hardware-card',
                        ),
                        padding: const EdgeInsets.all(8),
                        decoration: BoxDecoration(
                          color: c.surfaceCard,
                          borderRadius: BorderRadius.circular(14),
                          border: Border.all(color: c.borderHairline),
                        ),
                        child: SovereignControlCenterPopover(
                          controller: hw,
                          onClose: () {},
                          onOpenSettings: onOpenSettings,
                        ),
                      ),
                    ],
                  ),
                );
              },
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
