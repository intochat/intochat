part of 'live_desktop_shell.dart';

extension _LiveDesktopShellChromeExtension on _LiveDesktopShellState {
  Widget _buildExpandedDesktop({
    required UiColors c,
    required BrainSessionController session,
    required DesktopShellProjection projection,
    required DesktopWindowController wc,
    required Size size,
    required Size desk,
    required double topInset,
    required double barHeight,
    required bool isSplitTop,
    required bool hasFloatingSplitDock,
    required bool focusMode,
    required List<SmartAppTileSpec> launcherApps,
    required Set<String> openAppIds,
    required Set<String> pinnedAppIds,
    required List<DesktopWindowProjection> orderedWindows,
    required List<DesktopWindowProjection> visibleWindows,
    required DesktopWindowProjection? topWindow,
    required Map<String, DesktopWindowActions> windowActionsById,
    required DesktopGuestChromeConfig guestChrome,
  }) {
    return DecoratedBox(
      decoration: BoxDecoration(color: c.desktopTone(widget.desktopTone)),
      child: Stack(
        clipBehavior: Clip.none,
        children: [
          if (c.isGlass) _buildAmbientGlows(c),
          Positioned(
            left: 0,
            top: topInset,
            width: desk.width,
            height: desk.height,
            child: EmptyHome(
              apps: launcherApps,
              openAppIds: openAppIds,
              desktopTone: widget.desktopTone,
              onTogglePalette: widget.onTogglePalette,
              onAsk: (_) => _launchOrFocusApp('ino'),
              onOpenApps: () => _applyState(() {
                _popover = DesktopPopoverKind.none;
                _allAppsOpen = true;
              }),
            ),
          ),
          Positioned(
            left: 0,
            top: topInset,
            width: desk.width,
            height: desk.height,
            child: Stack(
              clipBehavior: Clip.none,
              children: [
                for (final spec in visibleWindows)
                  if (wc.stateFor(spec.id) case final winState?)
                    WindowFrame(
                      key: ValueKey('window:${spec.id}'),
                      window: winState,
                      focused: spec == topWindow,
                      forceZoom: focusMode,
                      desk: desk,
                      actions: windowActionsById[spec.id],
                      tabs: _buildWindowTabs(spec),
                      child: UiHeroShellWrapper(
                        sharedElementKey: 'window:${spec.appId}',
                        child: _buildWindowViewHost(
                          spec,
                          keyPrefix: 'viewport',
                        ),
                      ),
                    ),
              ],
            ),
          ),
          if (session.smart && !focusMode)
            Positioned(
              left: 0,
              top: topInset,
              width: desk.width,
              height: desk.height,
              child: _buildPresenceLayer(session),
            ),
          _buildOsBar(
            session: session,
            projection: projection,
            wc: wc,
            barHeight: barHeight,
            isSplitTop: isSplitTop,
            launcherApps: launcherApps,
            openAppIds: openAppIds,
            visibleWindows: visibleWindows,
            topWindow: topWindow,
            guestChrome: guestChrome,
          ),
          if (hasFloatingSplitDock)
            _buildFloatingSplitDock(
              barHeight: barHeight,
              launcherApps: launcherApps,
              openAppIds: openAppIds,
              topWindow: topWindow,
            ),
          Positioned.fill(
            child: IgnorePointer(
              child: BarTooltip(
                screen: size,
                barLayout: widget.barLayout,
                label: _popover == DesktopPopoverKind.none
                    ? _barTooltipLabel
                    : null,
                anchorX: _barTooltipAnchorX,
              ),
            ),
          ),
          _buildOverlayHost(
            session: session,
            wc: wc,
            size: size,
            barHeight: barHeight,
            isSplitTop: isSplitTop,
            launcherApps: launcherApps,
            pinnedAppIds: pinnedAppIds,
            orderedWindows: orderedWindows,
          ),
        ],
      ),
    );
  }

  Widget _buildOsBar({
    required BrainSessionController session,
    required DesktopShellProjection projection,
    required DesktopWindowController wc,
    required double barHeight,
    required bool isSplitTop,
    required List<SmartAppTileSpec> launcherApps,
    required Set<String> openAppIds,
    required List<DesktopWindowProjection> visibleWindows,
    required DesktopWindowProjection? topWindow,
    required DesktopGuestChromeConfig guestChrome,
  }) => Positioned(
    left: 0,
    right: 0,
    top: isSplitTop ? 0 : null,
    bottom: isSplitTop
        ? null
        : (widget.barLayout == BarLayout.classicBottom ? 0 : 6),
    height: barHeight,
    child: OsBar(
      barLayout: widget.barLayout,
      apps: launcherApps,
      openAppIds: openAppIds,
      focusedAppId: topWindow?.appId,
      paletteOpen: widget.paletteOpen,
      allAppsOpen: _allAppsOpen,
      showingDesktop: wc.showDesktopOnly || visibleWindows.isEmpty,
      notifications: session.unreadNotifications,
      presence: session.smart ? session.presenceState : null,
      computeSummary: session.computeSummary,
      showBarNotifications: widget.showBarNotifications,
      showBarCompute: widget.showBarCompute,
      showBarClock: widget.showBarClock,
      showDock: !isSplitTop,
      profileMenu: widget.profileMenu,
      statusChip: guestChrome.showPill
          ? GuestStatusPill(
              remaining: guestChrome.remaining,
              onSaveBrain: guestChrome.onSaveBrain,
            )
          : null,
      onTogglePalette: () {
        _applyState(() {
          _popover = DesktopPopoverKind.none;
          _allAppsOpen = false;
        });
        widget.onTogglePalette();
      },
      onToggleAllApps: () {
        _applyState(() {
          _popover = DesktopPopoverKind.none;
          _allAppsOpen = !_allAppsOpen;
        });
      },
      onToggleShowDesktop: () {
        _applyState(() {
          _popover = DesktopPopoverKind.none;
          _allAppsOpen = false;
        });
        wc.toggleShowDesktop();
      },
      onLaunchApp: (appId) {
        _applyState(() {
          _popover = DesktopPopoverKind.none;
          _allAppsOpen = false;
        });
        _launchOrFocusApp(appId);
      },
      onHoldToTalkChanged: (holding) {
        if (holding) {
          _applyState(() {
            _popover = DesktopPopoverKind.none;
            _allAppsOpen = false;
          });
          _launchOrFocusApp('ino');
        }
      },
      onSecondaryTapApp: (appId, globalPos) => _togglePopover(
        DesktopPopoverKind.dockMenu,
        anchorX: globalPos.dx,
        appId: appId,
      ),
      onHoverTooltip: (label, anchorX) {
        if (_barTooltipLabel != label || _barTooltipAnchorX != anchorX) {
          _applyState(() {
            _barTooltipLabel = label;
            _barTooltipAnchorX = anchorX;
          });
        }
      },
      onOpenCompute: () => _togglePopover(DesktopPopoverKind.tokens),
      onOpenNotifications: () =>
          _togglePopover(DesktopPopoverKind.notifications),
      onOpenClock: () => _togglePopover(DesktopPopoverKind.clock),
      sovereignHardware: _hardware,
      sovereignHardwareOpen: _popover == DesktopPopoverKind.sovereignHardware,
      onOpenSovereignHardware: () =>
          _togglePopover(DesktopPopoverKind.sovereignHardware),
      pinVaultStatus: projection.pinVault,
    ),
  );

  Widget _buildFloatingSplitDock({
    required double barHeight,
    required List<SmartAppTileSpec> launcherApps,
    required Set<String> openAppIds,
    required DesktopWindowProjection? topWindow,
  }) => Positioned(
    left: 0,
    right: 0,
    bottom: 6,
    height: barHeight,
    child: Center(
      child: OsFloatingDock(
        apps: launcherApps,
        openAppIds: openAppIds,
        focusedAppId: topWindow?.appId,
        onLaunchApp: (appId) {
          _applyState(() {
            _popover = DesktopPopoverKind.none;
            _allAppsOpen = false;
          });
          _launchOrFocusApp(appId);
        },
        onSecondaryTapApp: (appId, globalPos) => _togglePopover(
          DesktopPopoverKind.dockMenu,
          anchorX: globalPos.dx,
          appId: appId,
        ),
        onHoverTooltip: (label, anchorX) {
          if (_barTooltipLabel != label || _barTooltipAnchorX != anchorX) {
            _applyState(() {
              _barTooltipLabel = label;
              _barTooltipAnchorX = anchorX;
            });
          }
        },
      ),
    ),
  );
}
