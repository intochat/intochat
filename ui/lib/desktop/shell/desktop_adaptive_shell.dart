import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../src/widgets/ino/living_mascot.dart';
import 'compact_places.dart';
import '../bar/desktop_overlays.dart';
import 'empty_home.dart';

part 'desktop_adaptive_shell_views.dart';

const double kDesktopCompactBreakpoint = 600.0;

const double kDesktopExpandedBreakpoint = 1024.0;

enum DesktopAdaptiveLayoutMode { compact, medium }

class DesktopAdaptiveShell extends StatelessWidget {
  const DesktopAdaptiveShell({
    super.key,
    required this.mode,
    required this.barLayout,
    this.desktopTone = DesktopTone.cream,
    required this.mruWindows,
    required this.visibleWindows,
    required this.topWindow,
    required this.dockApps,
    required this.launcherApps,
    required this.showDesktopOnly,
    required this.allAppsOpen,
    required this.presenceState,
    required this.buildWindowViewHost,
    required this.onLaunchApp,
    required this.onToggleShowDesktop,
    required this.onFocusWindow,
    required this.onCloseWindow,
    required this.onAutoArrange,
    required this.onTogglePalette,
    required this.onSetAllAppsOpen,
    required this.onClearOverlays,
    required this.guestChrome,
    required this.place,
    required this.onSelectPlace,
    this.profileMenu,
    this.presenceLayer,
    this.sovereignHardware,
  });

  final DesktopAdaptiveLayoutMode mode;
  final BarLayout barLayout;
  final DesktopTone desktopTone;
  final List<DesktopWindowProjection> mruWindows;
  final List<DesktopWindowProjection> visibleWindows;
  final DesktopWindowProjection? topWindow;
  final List<SmartAppTileSpec> dockApps;
  final List<SmartAppTileSpec> launcherApps;
  final bool showDesktopOnly;
  final bool allAppsOpen;
  final PresenceState? presenceState;
  final Widget Function(DesktopWindowProjection window) buildWindowViewHost;
  final ValueChanged<String> onLaunchApp;
  final VoidCallback onToggleShowDesktop;
  final ValueChanged<String> onFocusWindow;
  final ValueChanged<DesktopWindowProjection> onCloseWindow;
  final VoidCallback onAutoArrange;
  final VoidCallback onTogglePalette;
  final ValueChanged<bool> onSetAllAppsOpen;
  final VoidCallback onClearOverlays;
  final DesktopGuestChromeConfig guestChrome;
  final CompactPlace place;
  final ValueChanged<CompactPlace> onSelectPlace;
  final Widget? profileMenu;
  final Widget? presenceLayer;
  final SovereignHardwareController? sovereignHardware;

  static const double kCompactTouchTargetMin = 44.0;

  List<UiNavBarItem> _buildAdaptiveNavItems() => const [
    UiNavBarItem(id: 'home', label: 'Home', icon: LucideIcons.house),
    UiNavBarItem(id: 'ino', label: 'Ino', icon: LucideIcons.messageSquare),
    UiNavBarItem(id: 'apps', label: 'Apps', icon: LucideIcons.layoutGrid),
    UiNavBarItem(id: 'settings', label: 'Settings', icon: LucideIcons.settings),
  ];

  int get _adaptiveSelectedIndex => switch (place) {
    CompactPlace.today => 0,
    CompactPlace.chat => 1,
    CompactPlace.apps || CompactPlace.active => 2,
    CompactPlace.you => 3,
  };

  Widget _buildSinglePaneContent({
    required BuildContext context,
    required VoidCallback onOpenApps,
  }) {
    Widget today() => EmptyHome(
      apps: launcherApps,
      desktopTone: desktopTone,
      onTogglePalette: onTogglePalette,
      onAsk: (_) {
        onClearOverlays();
        onLaunchApp('ino');
      },
      onOpenApps: onOpenApps,
    );

    final Widget pane = switch (place) {
      CompactPlace.apps => CompactAppsPage(
        apps: launcherApps,
        onOpenApp: onLaunchApp,
      ),
      CompactPlace.you => CompactYouPage(
        profileMenu: profileMenu,
        sovereignHardware: sovereignHardware,
        onOpenSettings: () {
          onClearOverlays();
          onLaunchApp('settings');
        },
        onOpenTheme: () {
          onClearOverlays();
          onLaunchApp('settings');
        },
        onOpenApps: onOpenApps,
        onOpenPalette: onTogglePalette,
        onOpenChat: () {
          onClearOverlays();
          onLaunchApp('ino');
        },
      ),
      CompactPlace.active => CompactActivePage(
        windows: mruWindows,
        onFocus: onFocusWindow,
        onClose: onCloseWindow,
        onOpenChat: () {
          onClearOverlays();
          onLaunchApp('ino');
        },
      ),
      CompactPlace.chat || CompactPlace.today =>
        topWindow != null ? buildWindowViewHost(topWindow!) : today(),
    };

    return UiFadeThroughTransition(
      contentKey: (place, topWindow?.id),
      child: pane,
    );
  }

  static Future<void> showActiveAppsSheet({
    required BuildContext context,
    required List<DesktopWindowProjection> mruWindows,
    required ValueChanged<String> onFocusWindow,
    required ValueChanged<DesktopWindowProjection> onCloseWindow,
  }) {
    return showUiSheet<void>(
      context: context,
      compactBreakpoint: kDesktopCompactBreakpoint,
      builder: (sheetCtx) {
        final uiColors = UiColors.of(sheetCtx);
        return UiSheet(
          title: 'Active Apps',
          subtitle: mruWindows.isEmpty
              ? 'No open apps'
              : '${mruWindows.length} running',
          showDragHandle: true,
          semanticsId: 'adaptive-sheet:active-apps',
          child: mruWindows.isEmpty
              ? Padding(
                  padding: const EdgeInsets.symmetric(vertical: 16),
                  child: Text(
                    'Launch an app from Ino or All Apps to get started.',
                    style: TextStyle(color: uiColors.muted, fontSize: 13),
                  ),
                )
              : ConstrainedBox(
                  constraints: const BoxConstraints(maxHeight: 360),
                  child: ListView.separated(
                    shrinkWrap: true,
                    itemCount: mruWindows.length,
                    separatorBuilder: (_, _) => const SizedBox(height: 6),
                    itemBuilder: (_, idx) {
                      final w = mruWindows[idx];
                      return Material(
                        type: MaterialType.transparency,
                        child: ListTile(
                          dense: true,
                          shape: RoundedRectangleBorder(
                            borderRadius: BorderRadius.circular(10),
                          ),
                          tileColor: uiColors.surface,
                          leading: IcAppIcon(appId: w.appId, size: 22),
                          title: Text(
                            w.title,
                            style: TextStyle(
                              color: uiColors.strong,
                              fontWeight: FontWeight.w600,
                            ),
                          ),
                          trailing: IconButton(
                            icon: Icon(
                              LucideIcons.x,
                              size: 16,
                              color: uiColors.muted,
                            ),
                            tooltip: 'Close ${w.title}',
                            onPressed: () {
                              Navigator.of(sheetCtx).pop();
                              onCloseWindow(w);
                            },
                          ),
                          onTap: () {
                            Navigator.of(sheetCtx).pop();
                            onFocusWindow(w.id);
                          },
                        ),
                      );
                    },
                  ),
                ),
        );
      },
    );
  }

  static Future<void> showAllAppsSheet({
    required BuildContext context,
    required List<SmartAppTileSpec> launcherApps,
    required ValueChanged<String> onLaunchApp,
  }) {
    return showUiSheet<void>(
      context: context,
      compactBreakpoint: kDesktopCompactBreakpoint,
      builder: (sheetCtx) {
        final uiColors = UiColors.of(sheetCtx);
        return UiSheet(
          title: 'All Apps',
          subtitle: '${launcherApps.length} available',
          showDragHandle: true,
          semanticsId: 'adaptive-sheet:all-apps',
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxHeight: 420),
            child: GridView.builder(
              shrinkWrap: true,
              gridDelegate: const SliverGridDelegateWithFixedCrossAxisCount(
                crossAxisCount: 3,
                mainAxisSpacing: 10,
                crossAxisSpacing: 10,
                childAspectRatio: 0.95,
              ),
              itemCount: launcherApps.length,
              itemBuilder: (_, idx) {
                final spec = launcherApps[idx];
                return Material(
                  color: uiColors.surface,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(12),
                    side: BorderSide(color: uiColors.hairline),
                  ),
                  clipBehavior: Clip.antiAlias,
                  child: InkWell(
                    borderRadius: BorderRadius.circular(12),
                    onTap: () {
                      Navigator.of(sheetCtx).pop();
                      onLaunchApp(spec.id);
                    },
                    child: Padding(
                      padding: const EdgeInsets.all(8),
                      child: Column(
                        mainAxisAlignment: MainAxisAlignment.center,
                        children: [
                          IcAppIcon(
                            appId: spec.id,
                            icon: spec.icon,
                            accentHex: spec.accentHex,
                            size: 26,
                          ),
                          const SizedBox(height: 6),
                          Text(
                            spec.name,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            textAlign: TextAlign.center,
                            style: TextStyle(
                              color: uiColors.strong,
                              fontSize: 11.5,
                              fontWeight: FontWeight.w600,
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
                );
              },
            ),
          ),
        );
      },
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return switch (mode) {
      DesktopAdaptiveLayoutMode.compact => _buildCompactShell(context, c),
      DesktopAdaptiveLayoutMode.medium => _buildMediumShell(context, c),
    };
  }
}

