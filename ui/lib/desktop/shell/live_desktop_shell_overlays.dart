part of 'live_desktop_shell.dart';

extension _LiveDesktopShellOverlaysExtension on _LiveDesktopShellState {
  Widget _buildOverlayHost({
    required BrainSessionController session,
    required DesktopWindowController wc,
    required Size size,
    required double barHeight,
    required bool isSplitTop,
    required List<SmartAppTileSpec> launcherApps,
    required Set<String> pinnedAppIds,
    required List<DesktopWindowProjection> orderedWindows,
  }) => Positioned.fill(
    child: DesktopChromeOverlayHost(
      popover: _popover == DesktopPopoverKind.none
          ? null
          : DesktopPopoverOverlayConfig(
              kind: _popover,
              screen: size,
              barLayout: widget.barLayout,
              anchorX: _popoverAnchorX,
              dockAppId: _dockMenuAppId,
              dockAppTitle: _dockMenuAppId == null
                  ? null
                  : session.titleForAppId(_dockMenuAppId!),
              computeSummary: session.computeSummary,
              computeLoading: session.computeLoading,
              sovereignHardware: _hardware,
              backdropTop: isSplitTop && _popover != DesktopPopoverKind.dockMenu
                  ? barHeight
                  : 0,
              backdropBottom:
                  isSplitTop && _popover != DesktopPopoverKind.dockMenu
                  ? 0
                  : barHeight,
              notificationsCount: session.unreadNotifications,
              notifications: session.notifications,
              notificationsLoaded: session.notificationsLoaded,
              notificationsLoading: session.notificationsLoading,
              pinnedAppIds: pinnedAppIds,
              windows: wc.windowSummaries(pinnedAppIds),
              onClose: () =>
                  _applyState(() => _popover = DesktopPopoverKind.none),
              onOpenSettings: () {
                final targetApp = _dockMenuAppId;
                _applyState(() => _popover = DesktopPopoverKind.none);
                if (targetApp != null && targetApp.isNotEmpty) {
                  _openAppGraph(targetApp);
                } else {
                  _launchOrFocusApp('settings');
                }
              },
              onOpenComputeSettings: () {
                if (widget.onOpenCompute != null) {
                  widget.onOpenCompute!();
                } else {
                  _launchOrFocusApp('settings', settingsSection: 'billing');
                }
              },
              onMarkNotificationRead: session.markNotificationRead,
              onMarkAllNotificationsRead: session.markAllNotificationsRead,
              onClearNotifications: session.clearNotifications,
              onFocusWindow: wc.focusWindowById,
              onNewWindowForApp: _launchOrFocusApp,
              onTogglePinApp: (appId) {
                if (appId.trim().isNotEmpty) {
                  wc.togglePinApp(appId.trim(), pinnedAppIds);
                }
              },
              onQuitApp: (appId) {
                final cleanId = appId.trim();
                if (cleanId.isNotEmpty) {
                  unawaited(session.closeApp(cleanId));
                }
              },
            ),
      windowSwitcher: _switcherOpen && orderedWindows.isNotEmpty
          ? DesktopWindowSwitcherConfig(
              windows: wc.windowSummaries(pinnedAppIds),
              selectedIndex: _switcherIndex,
              onSelectWindow: (summary) {
                _applyState(() => _switcherOpen = false);
                wc.focusWindowById(summary.windowId);
              },
              onCancel: () => _applyState(() => _switcherOpen = false),
            )
          : null,
      allAppsOpen: _allAppsOpen,
      launcherApps: launcherApps,
      onCloseAllApps: () => _applyState(() => _allAppsOpen = false),
      onLaunchApp: (appId) {
        _applyState(() => _allAppsOpen = false);
        _launchOrFocusApp(appId);
      },
      onLaunchCreativeStudio: (studioId) {
        _applyState(() => _allAppsOpen = false);
        _launchOrFocusApp(studioId);
      },
    ),
  );
}
