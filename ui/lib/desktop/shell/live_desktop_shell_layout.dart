part of 'live_desktop_shell.dart';

extension _LiveDesktopShellLayoutExtension on _LiveDesktopShellState {
  List<DesktopTabSpec> _buildWindowTabs(DesktopWindowProjection spec) => [
    for (var i = 0; i < spec.tabs.length; i++)
      DesktopTabSpec(
        key: spec.tabs[i].id,
        label: spec.tabs[i].title,
        selected: spec.tabs[i].selected,
        onTap: () {
          if (!spec.tabs[i].selected) {
            unawaited(_session.selectTab(spec.id, i));
          }
        },
      ),
  ];

  Widget _buildWindowViewHost(
    DesktopWindowProjection spec, {
    required String keyPrefix,
  }) => AppSurfaceFactory.build(
    windowId: spec.id,
    appId: spec.appId,
    viewportUri: spec.viewportUri,
    session: _session,
    router: _router,
    onLaunchApp: (appId, {openInput}) =>
        _launchOrFocusApp(appId, openInput: openInput),
    keyPrefix: keyPrefix,
    onStatus: (status) => _windows.stateFor(spec.id)?.setAppStatus(status),
    onChatNavigate: _handleChatNavigate,
    chatInitialMode: _chatInitialMode,
    chatInitialThreadId: _chatInitialThreadId,
    chatInitialFriendsTab: _chatInitialFriendsTab,
    chatNavigationNonce: _chatNavigationNonce,
    reloadEpoch: _windows.stateFor(spec.id)?.reloadEpoch ?? 0,
  );

  Widget _buildPresenceLayer(BrainSessionController session) => PresenceLayer(
    presence: session.presenceStream,
    enabled: session.smart,
    onOpenIno: () => _launchOrFocusApp('ino'),
    onAction: (action) {
      if (action.kind == 'open' || action.kind == 'navigate') {
        _launchOrFocusApp(action.argument);
      }
    },
  );

  Widget _buildAmbientGlows(UiColors c) => Positioned.fill(
    child: IgnorePointer(
      child: DecoratedBox(
        decoration: BoxDecoration(
          gradient: RadialGradient(
            center: const Alignment(-0.6, -0.7),
            radius: 0.9,
            colors: [
              c.accent.withValues(alpha: c.isDark ? 0.16 : 0.08),
              UiColors.transparent,
            ],
          ),
        ),
        child: DecoratedBox(
          decoration: BoxDecoration(
            gradient: RadialGradient(
              center: const Alignment(0.7, 0.6),
              radius: 0.85,
              colors: [
                c.secondaryGlow.withValues(alpha: c.isDark ? 0.12 : 0.06),
                UiColors.transparent,
              ],
            ),
          ),
        ),
      ),
    ),
  );

  Widget _buildLoadingOrError(BrainSessionController session, UiColors c) {
    if (session.desktopError != null) {
      final friendly = FriendlyErrorFormatter.format(
        session.desktopError!,
        action: 'load your desktop',
      );
      return ColoredBox(
        color: c.desktopTone(widget.desktopTone),
        child: Center(
          child: Padding(
            padding: const EdgeInsets.all(24),
            child: UiErrorBoundaryCard(
              title: 'Couldn\'t open your desktop',
              message: friendly.summary,
              detail: friendly.technicalDetails,
              onRetry: () => unawaited(session.reloadDesktop()),
            ),
          ),
        ),
      );
    }
    return ColoredBox(
      color: c.desktopTone(widget.desktopTone),
      child: const Center(
        child: UiLottie(
          asset: 'assets/lottie/loading_orbit.json',
          width: 56,
          height: 56,
          fallbackIcon: 'brain-circuit',
        ),
      ),
    );
  }

  Widget _buildDesktopBody(
    BuildContext context, {
    required BrainSessionController session,
    required DesktopShellProjection projection,
    required UiColors c,
  }) {
    final windows = projection.windows;
    final pinnedAppIds = {for (final pin in projection.pins) pin.toLowerCase()};
    final launcherApps = session.launcherApps;
    final dockApps = session.dockApps;

    final wc = _windows;
    final orderedWindows = wc.orderedWindows;
    final mruWindows = wc.mruWindows;
    final visibleWindows = wc.visibleWindows;
    final topWindow = wc.topWindow;
    final openAppIds = {for (final w in windows) w.appId};
    final windowActionsById = <String, DesktopWindowActions>{
      for (final spec in visibleWindows)
        spec.id: ?wc.actionsFor(
          spec,
          pinnedAppIds: pinnedAppIds,
          onInspectSandbox: _inspectSandbox,
          onOpenAppSettings: _openAppSettings,
          onAskCreativeDirector: (appId) => _launchOrFocusApp(
            'ino',
            openInput: '@creative-director Help review our $appId studio work',
          ),
          onRevealInFiles: (_) => _launchOrFocusApp('files'),
          onShareToSpaceChannel: (appId) =>
              _launchOrFocusApp('ino', openInput: 'Share $appId work to Space'),
        ),
    };

    if (_hardware.isLocked) {
      return SovereignLockOverlay(
        controller: _hardware,
        brainLabel: session.brainId,
      );
    }

    final barHeight = UiTokens.of(context).osBarHeight;

    return Shortcuts(
      shortcuts: kNavigationShortcuts,
      child: Actions(
        actions: <Type, Action<Intent>>{
          NavigationBackIntent: CallbackAction<NavigationBackIntent>(
            onInvoke: (_) {
              if (_navigation.canGoBack) {
                unawaited(_navigation.navigateBack());
              }
              return null;
            },
          ),
          NavigationForwardIntent: CallbackAction<NavigationForwardIntent>(
            onInvoke: (_) {
              if (_navigation.canGoForward) {
                unawaited(_navigation.navigateForward());
              }
              return null;
            },
          ),
          CommandPaletteIntent: CallbackAction<CommandPaletteIntent>(
            onInvoke: (_) {
              widget.onTogglePalette();
              return null;
            },
          ),
          DismissOverlayIntent: CallbackAction<DismissOverlayIntent>(
            onInvoke: (_) {
              _dismissTopOverlay();
              return null;
            },
          ),
        },
        child: Listener(
          behavior: HitTestBehavior.translucent,
          onPointerDown: (_) => _hardware.recordUserActivity(),
          onPointerMove: (_) => _hardware.recordUserActivity(),
          child: LayoutBuilder(
            builder: (context, constraints) {
              final size = constraints.biggest;
              final isCompact = size.width < kDesktopCompactBreakpoint;
              final isMedium =
                  size.width >= kDesktopCompactBreakpoint &&
                  size.width < kDesktopExpandedBreakpoint;
              final focusMode =
                  size.width < kDesktopExpandedBreakpoint || size.height < 640;
              final isSplitTop = widget.barLayout == BarLayout.splitTop;
              final hasFloatingSplitDock =
                  isSplitTop &&
                  launcherApps.any((spec) => openAppIds.contains(spec.id));
              final topInset = isSplitTop ? barHeight : 0.0;
              final bottomReserve = isSplitTop
                  ? (hasFloatingSplitDock ? barHeight + 8.0 : 0.0)
                  : (barHeight + 8.0);
              final rawDeskHeight = size.height - topInset - bottomReserve;
              final desk = Size(
                size.width,
                rawDeskHeight < 320.0 ? 320.0 : rawDeskHeight,
              );
              _scheduleDeskSizeSync(desk);
              final guestChrome = _guestChromeFor(session.brainId);

              if (isCompact || isMedium) {
                return DesktopAdaptiveShell(
                  mode: isCompact
                      ? DesktopAdaptiveLayoutMode.compact
                      : DesktopAdaptiveLayoutMode.medium,
                  barLayout: widget.barLayout,
                  desktopTone: widget.desktopTone,
                  mruWindows: mruWindows,
                  visibleWindows: visibleWindows,
                  topWindow: topWindow,
                  dockApps: dockApps,
                  launcherApps: launcherApps,
                  showDesktopOnly: wc.showDesktopOnly,
                  allAppsOpen: _allAppsOpen,
                  presenceState: session.presenceState,
                  profileMenu: widget.profileMenu,
                  presenceLayer: !isCompact && session.smart
                      ? _buildPresenceLayer(session)
                      : null,
                  buildWindowViewHost: (window) => _buildWindowViewHost(
                    window,
                    keyPrefix: 'adaptive-viewport',
                  ),
                  onLaunchApp: _launchOrFocusApp,
                  place: _compactPlace,
                  onSelectPlace: (place) =>
                      _applyState(() => _compactPlace = place),
                  onToggleShowDesktop: wc.toggleShowDesktop,
                  onFocusWindow: wc.focusWindowById,
                  onCloseWindow: wc.closeWindow,
                  onAutoArrange: () => wc.autoArrange(desk),
                  onTogglePalette: widget.onTogglePalette,
                  onSetAllAppsOpen: (open) =>
                      _applyState(() => _allAppsOpen = open),
                  onClearOverlays: _clearTransientOverlays,
                  guestChrome: guestChrome,
                  sovereignHardware: _hardware,
                );
              }

              return _buildExpandedDesktop(
                c: c,
                session: session,
                projection: projection,
                wc: wc,
                size: size,
                desk: desk,
                topInset: topInset,
                barHeight: barHeight,
                isSplitTop: isSplitTop,
                hasFloatingSplitDock: hasFloatingSplitDock,
                focusMode: focusMode,
                launcherApps: launcherApps,
                openAppIds: openAppIds,
                pinnedAppIds: pinnedAppIds,
                orderedWindows: orderedWindows,
                visibleWindows: visibleWindows,
                topWindow: topWindow,
                windowActionsById: windowActionsById,
                guestChrome: guestChrome,
              );
            },
          ),
        ),
      ),
    );
  }
}
