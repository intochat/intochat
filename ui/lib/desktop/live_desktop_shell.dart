import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../workspace/chat/chat_workspace_controller.dart';
import '../workspace/chat/chat_workspace_window.dart';
import '../workspace/files/files_workspace_window.dart';
import '../workspace/friends/friends_controller.dart';
import '../workspace/shell_activation_router.dart';
import 'compact_places.dart';
import 'desktop_adaptive_shell.dart';
import 'desktop_overlays.dart';
import 'guest_status_pill.dart';
import 'desktop_window_controller.dart';
import 'os_bar.dart';
import 'presence_layer.dart';
import 'today_home.dart';
import 'window_frame.dart';
import '../stage/stage_shell.dart';

/// Live Desktop OS Shell & Floating Acrylic Window Manager backed by
/// [DesktopShellProjection], [BrainSessionScope], [DesktopWindowController],
/// and [ShellActivationRouter].
class LiveDesktopShell extends StatefulWidget {
  const LiveDesktopShell({
    super.key,
    required this.stylePreset,
    required this.barLayout,
    this.appearanceMode = ThemeMode.system,
    this.desktopTone = DesktopTone.cream,
    this.showBarNotifications = true,
    this.showBarCompute = true,
    this.showBarClock = true,
    required this.paletteOpen,
    required this.onTogglePalette,
    required this.onSelectPreset,
    this.onSelectThemeMode,
    required this.onCycleBarLayout,
    this.onOpenCompute,
    this.profileMenu,
    this.isGuest,
    this.isEphemeral,
    this.guestRemaining,
    this.onSaveBrain,
    this.activationRouter,
    this.windowController,
  });

  final IcStylePreset stylePreset;
  final BarLayout barLayout;
  final ThemeMode appearanceMode;
  final DesktopTone desktopTone;
  final bool showBarNotifications;
  final bool showBarCompute;
  final bool showBarClock;
  final bool paletteOpen;
  final VoidCallback onTogglePalette;
  final ValueChanged<IcStylePreset> onSelectPreset;
  final ValueChanged<ThemeMode>? onSelectThemeMode;
  final VoidCallback onCycleBarLayout;
  final VoidCallback? onOpenCompute;
  final Widget? profileMenu;

  /// True when the active session runs on a Day-0 guest brain (`null` falls back to `brainId` `try-` prefix).
  final bool? isGuest;

  /// True when the active brain is ephemeral (in-RAM temporary session).
  final bool? isEphemeral;

  /// Optional remaining lifetime shown in the guest status pill (defaults to `24h`).
  final Duration? guestRemaining;

  /// Triggered when the guest taps `Save My Brain →`.
  final VoidCallback? onSaveBrain;

  /// Shared activation/navigation router owned by `WorkspaceApp`. When omitted
  /// (e.g. in standalone widget tests), a local router backed by
  /// [BrainSessionScope] is created automatically.
  final ShellActivationRouter? activationRouter;

  /// Optional externally managed [DesktopWindowController].
  final DesktopWindowController? windowController;

  @override
  State<LiveDesktopShell> createState() => _LiveDesktopShellState();
}

class _LiveDesktopShellState extends State<LiveDesktopShell> {
  DesktopWindowController? _windowController;
  bool _ownsWindowController = false;
  ShellActivationRouter? _localRouter;
  ShellActivationRouter? _attachedRouter;
  DesktopActivationDelegate? _desktopDelegate;
  BrainSessionController? _attachedSession;

  DesktopPopoverKind _popover = DesktopPopoverKind.none;
  double _popoverAnchorX = 0;
  String? _dockMenuAppId;
  String? _barTooltipLabel;
  double _barTooltipAnchorX = 0;
  bool _allAppsOpen = false;
  bool _switcherOpen = false;
  int _switcherIndex = 0;
  Size? _pendingDeskSize;
  CompactPlace _compactPlace = CompactPlace.today;
  ChatWorkspaceMode _chatInitialMode = ChatWorkspaceMode.thread;
  String? _chatInitialThreadId;
  FriendsTab? _chatInitialFriendsTab;
  int _chatNavigationNonce = 0;

  void _handleChatNavigate({
    required String mode,
    String? threadId,
    String? section,
  }) {
    final nextMode = switch (mode) {
      'people' => ChatWorkspaceMode.people,
      'history' => ChatWorkspaceMode.history,
      _ => ChatWorkspaceMode.thread,
    };
    final nextFriendsTab = switch (section?.trim().toLowerCase()) {
      'requests' => FriendsTab.requests,
      'code' || 'codes' => FriendsTab.codes,
      'add' || 'connected' => FriendsTab.connected,
      _ => null,
    };
    if (!mounted) return;
    setState(() {
      _chatInitialMode = nextMode;
      _chatInitialThreadId = threadId;
      _chatInitialFriendsTab = nextFriendsTab;
      _chatNavigationNonce++;
    });
  }

  BrainSessionController get _session => BrainSessionScope.readOf(context)!;
  DesktopWindowController get _windows => _windowController!;
  ShellActivationRouter get _router => widget.activationRouter ?? _localRouter!;

  DesktopGuestChromeConfig _guestChromeFor(String brainId) =>
      DesktopGuestChromeConfig(
        showPill: resolveIsGuestSession(
          isGuest: widget.isGuest,
          isEphemeral: widget.isEphemeral,
          brainId: brainId,
        ),
        remaining: widget.guestRemaining,
        onSaveBrain: widget.onSaveBrain,
      );

  void _clearTransientOverlays() {
    setState(() {
      _popover = DesktopPopoverKind.none;
      _allAppsOpen = false;
    });
  }

  @override
  void initState() {
    super.initState();
    HardwareKeyboard.instance.addHandler(_onHardwareKey);
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final session = BrainSessionScope.of(context);
    if (!identical(_attachedSession, session)) {
      _attachedSession?.enableDesktopSession(false, notify: false);
      _attachedSession = session;
    }
    session.enableDesktopSession(true);

    if (widget.windowController != null) {
      if (!identical(_windowController, widget.windowController)) {
        _detachWindowController();
        _windowController = widget.windowController;
        _ownsWindowController = false;
        _windowController!.addListener(_onWindowControllerChanged);
      }
      _windowController!.attachSession(session);
    } else if (_windowController == null) {
      _windowController = DesktopWindowController(session: session);
      _ownsWindowController = true;
      _windowController!.addListener(_onWindowControllerChanged);
    } else {
      _windowController!.attachSession(session);
    }

    _syncRouterAttachment(session);
  }

  @override
  void didUpdateWidget(LiveDesktopShell oldWidget) {
    super.didUpdateWidget(oldWidget);
    final session = _attachedSession;
    if (session == null) return;
    if (oldWidget.windowController != widget.windowController) {
      _detachWindowController();
      if (widget.windowController != null) {
        _windowController = widget.windowController;
        _ownsWindowController = false;
      } else {
        _windowController = DesktopWindowController(session: session);
        _ownsWindowController = true;
      }
      _windowController!.addListener(_onWindowControllerChanged);
      _windowController!.attachSession(session);
    }
    if (oldWidget.activationRouter != widget.activationRouter) {
      _syncRouterAttachment(session);
    }
  }

  void _syncRouterAttachment(BrainSessionController session) {
    final targetRouter =
        widget.activationRouter ??
        (_localRouter ??= ShellActivationRouter(
          readState: () => ShellRoutingState(
            currentBrain: _attachedSession?.brainId ?? session.brainId,
            isDesktopRoot: true,
          ),
          sendAct: (_, event) =>
              (_attachedSession ?? session).sendAction(event),
          isMounted: () => mounted,
        ));

    final isStandalone = widget.activationRouter == null;
    final nextDelegate = DesktopActivationDelegate(
      findOpenWindow: (appId) => _windows.findOpenWindowForApp(appId),
      focusWindow: (win) => _windows.focusWindow(win),
      openApp: (appId) => (_attachedSession ?? session).openApp(appId),
      onShowDesktopCleared: () => _windows.setShowDesktopOnly(false),
      onWindowNavigated: ({windowId, appId}) =>
          _windows.bumpReloadEpoch(windowId: windowId, appId: appId),
      requestShellOperation: (app, op, input) =>
          (_attachedSession ?? session).requestShellOperation(app, op, input),
      onChatNavigate: _handleChatNavigate,
      onNotifyStandaloneActivation: isStandalone
          ? (action) => (_attachedSession ?? session).activate(action)
          : null,
    );

    if (_attachedRouter != null && _desktopDelegate != null) {
      _attachedRouter!.detachDesktop(_desktopDelegate!);
    }
    _desktopDelegate = nextDelegate;
    _attachedRouter = targetRouter;
    targetRouter.attachDesktop(nextDelegate);
  }

  void _onWindowControllerChanged() {
    if (mounted) setState(() {});
  }

  void _detachWindowController() {
    final wc = _windowController;
    if (wc == null) return;
    wc.removeListener(_onWindowControllerChanged);
    if (_ownsWindowController) {
      wc.dispose();
    }
    _windowController = null;
    _ownsWindowController = false;
  }

  @override
  void dispose() {
    HardwareKeyboard.instance.removeHandler(_onHardwareKey);
    if (_attachedRouter != null && _desktopDelegate != null) {
      _attachedRouter!.detachDesktop(_desktopDelegate!);
    }
    _attachedRouter = null;
    _desktopDelegate = null;
    _attachedSession?.enableDesktopSession(false, notify: false);
    _attachedSession = null;
    _detachWindowController();
    super.dispose();
  }

  void _scheduleDeskSizeSync(Size desk) {
    if (_windows.deskSize == desk || _pendingDeskSize == desk) return;
    _pendingDeskSize = desk;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      final next = _pendingDeskSize;
      _pendingDeskSize = null;
      if (!mounted || next == null) return;
      _windows.updateDeskSize(next);
    });
  }

  void _launchOrFocusApp(
    String appId, {
    String? settingsSection,
    String? openInput,
  }) {
    final normalized = appId.trim().toLowerCase();
    if (normalized == 'stage') {
      _openStagePreview();
      return;
    }
    final isChat = const {
      'ino',
      'chat',
      'friends',
      'app.ino',
      'app.chat',
      'app.friends',
    }.contains(normalized);
    setState(() {
      _compactPlace = isChat ? CompactPlace.chat : CompactPlace.active;
    });
    unawaited(
      _router.launchOrFocusApp(
        appId,
        settingsSection: settingsSection,
        openInput: openInput,
      ),
    );
  }

  void _openStagePreview() {
    unawaited(
      Navigator.of(context).push(
        MaterialPageRoute<void>(
          builder: (_) => const StageShell(),
          settings: const RouteSettings(name: '/stage'),
        ),
      ),
    );
  }

  SmartAppTileSpec _stageTile(UiColors c) => SmartAppTileSpec(
    id: 'stage',
    name: 'Stage',
    icon: LucideIcons.layoutPanelLeft,
    color: c.accentTint,
    neuronUri: 'neuron://local/apps/stage',
    category: 'Core',
    description: 'A shared canvas and conversation with Ino',
  );

  void _openAppGraph(String appId) => _launchOrFocusApp(
    'creator',
    openInput: 'node:${_session.brainId}/apps/$appId',
  );

  // A window's "App settings" lands on that app's page under Settings > Apps.
  void _openAppSettings(String appId) =>
      _launchOrFocusApp('settings', settingsSection: 'apps/$appId');

  void _inspectSandbox(String appId) {
    unawaited(
      _router.launchOrFocusApp(
        'creator',
        operation: 'inspect',
        extra: {'resource': 'app.$appId'},
      ),
    );
  }

  bool _onHardwareKey(KeyEvent e) {
    if (!mounted) return false;
    final kb = HardwareKeyboard.instance;

    if (e is KeyUpEvent &&
        (e.physicalKey == PhysicalKeyboardKey.altLeft ||
            e.physicalKey == PhysicalKeyboardKey.altRight ||
            e.logicalKey == LogicalKeyboardKey.altLeft ||
            e.logicalKey == LogicalKeyboardKey.altRight)) {
      if (_switcherOpen) {
        final mru = _windows.mruWindows;
        setState(() => _switcherOpen = false);
        if (mru.isNotEmpty) {
          _windows.focusWindow(mru[_switcherIndex.clamp(0, mru.length - 1)]);
        }
        return true;
      }
      return false;
    }

    if (e is KeyUpEvent) return false;

    if (kb.isAltPressed &&
        (e.physicalKey == PhysicalKeyboardKey.backquote ||
            e.logicalKey == LogicalKeyboardKey.backquote)) {
      final mru = _windows.mruWindows;
      if (mru.isEmpty) return false;
      setState(() {
        _popover = DesktopPopoverKind.none;
        if (!_switcherOpen) {
          _switcherOpen = true;
          _switcherIndex = mru.length > 1 ? 1 : 0;
        } else {
          final delta = kb.isShiftPressed ? -1 : 1;
          _switcherIndex = (_switcherIndex + delta) % mru.length;
          if (_switcherIndex < 0) _switcherIndex += mru.length;
        }
      });
      return true;
    }

    if (e.logicalKey == LogicalKeyboardKey.escape && e is KeyDownEvent) {
      if (_allAppsOpen) {
        setState(() => _allAppsOpen = false);
        return true;
      }
      if (_switcherOpen) {
        setState(() => _switcherOpen = false);
        return true;
      }
      if (_popover != DesktopPopoverKind.none) {
        setState(() => _popover = DesktopPopoverKind.none);
        return true;
      }
    }

    return false;
  }

  void _togglePopover(
    DesktopPopoverKind kind, {
    double anchorX = 0,
    String? appId,
  }) {
    setState(() {
      if (_popover == kind &&
          (_dockMenuAppId == appId || kind != DesktopPopoverKind.dockMenu)) {
        _popover = DesktopPopoverKind.none;
        _dockMenuAppId = null;
      } else {
        _popover = kind;
        _popoverAnchorX = anchorX;
        _dockMenuAppId = appId;
      }
    });
    if (_popover == DesktopPopoverKind.notifications) {
      unawaited(_session.loadNotifications());
    } else if (_popover == DesktopPopoverKind.tokens) {
      unawaited(_session.loadCompute());
    }
  }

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
  }) {
    if (spec.appId == 'files' || spec.appId == 'app.files') {
      return WindowStatusScope(
        onStatus: (status) => _windows.stateFor(spec.id)?.setAppStatus(status),
        child: FilesWorkspaceWindow(
          key: ValueKey('$keyPrefix:files:${spec.id}'),
          session: _session,
          onAskIno: (item) {
            _launchOrFocusApp('ino');
          },
          onOpenSettings: () => _launchOrFocusApp('settings'),
        ),
      );
    }
    if (spec.appId == 'ino' ||
        spec.appId == 'app.ino' ||
        spec.appId == 'chat' ||
        spec.appId == 'app.chat') {
      return WindowStatusScope(
        onStatus: (status) => _windows.stateFor(spec.id)?.setAppStatus(status),
        child: ChatWorkspaceWindow(
          key: ValueKey('$keyPrefix:chat:${spec.id}'),
          session: _session,
          initialMode: _chatInitialMode,
          initialThreadId: _chatInitialThreadId,
          initialFriendsTab: _chatInitialFriendsTab,
          navigationNonce: _chatNavigationNonce,
        ),
      );
    }
    if (spec.appId == 'friends' || spec.appId == 'app.friends') {
      return WindowStatusScope(
        onStatus: (status) => _windows.stateFor(spec.id)?.setAppStatus(status),
        child: ChatWorkspaceWindow(
          key: ValueKey('$keyPrefix:friends-chat:${spec.id}'),
          session: _session,
          initialMode: ChatWorkspaceMode.people,
          initialFriendsTab: _chatInitialFriendsTab,
          navigationNonce: _chatNavigationNonce,
        ),
      );
    }
    return WindowStatusScope(
      onStatus: (status) => _windows.stateFor(spec.id)?.setAppStatus(status),
      child: ViewHost(
        key: ValueKey(
          '$keyPrefix:${spec.viewportUri}:${_windows.stateFor(spec.id)?.reloadEpoch ?? 0}',
        ),
        kind: 'viewport',
        name: spec.viewportUri,
        signals: _session.journalFor(spec.viewportUri),
        overrides: ViewHostOverrides(
          onActivate: (activation) =>
              unawaited(_router.activate(activation, sourceAppId: spec.appId)),
        ),
      ),
    );
  }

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

  @override
  Widget build(BuildContext context) {
    final session = BrainSessionScope.of(context);
    final projection = session.projection;
    final c = UiColors.of(context);

    if (projection == null) {
      if (session.desktopError != null) {
        return ColoredBox(
          color: c.desktopTone(widget.desktopTone),
          child: Center(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Text('${session.desktopError}'),
                const SizedBox(height: 12),
                TextButton(
                  onPressed: () => unawaited(session.reloadDesktop()),
                  child: const Text('Retry'),
                ),
              ],
            ),
          ),
        );
      }
      return ColoredBox(
        color: c.desktopTone(widget.desktopTone),
        child: const Center(child: CircularProgressIndicator()),
      );
    }

    final windows = projection.windows;
    final pinnedAppIds = {for (final pin in projection.pins) pin.toLowerCase()};
    final launcherApps = [
      _stageTile(c),
      ...session.launcherApps.where((app) => app.id != 'stage'),
    ];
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
        ),
    };

    return LayoutBuilder(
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
        final topInset = isSplitTop ? kOsBarHeight : 0.0;
        final bottomReserve = isSplitTop
            ? (hasFloatingSplitDock ? kOsBarHeight + 8.0 : 0.0)
            : (kOsBarHeight + 8.0);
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
            stylePreset: widget.stylePreset,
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
            buildWindowViewHost: (window) =>
                _buildWindowViewHost(window, keyPrefix: 'adaptive-viewport'),
            onLaunchApp: _launchOrFocusApp,
            place: _compactPlace,
            onSelectPlace: (place) => setState(() => _compactPlace = place),
            onOpenStage: _openStagePreview,
            onToggleShowDesktop: wc.toggleShowDesktop,
            onFocusWindow: wc.focusWindowById,
            onCloseWindow: wc.closeWindow,
            unreadNotifications: session.unreadNotifications,
            onAutoArrange: () => wc.autoArrange(desk),
            onTogglePalette: widget.onTogglePalette,
            onSetAllAppsOpen: (open) => setState(() => _allAppsOpen = open),
            onClearOverlays: _clearTransientOverlays,
            guestChrome: guestChrome,
          );
        }

        return DecoratedBox(
          decoration: BoxDecoration(color: c.desktopTone(widget.desktopTone)),
          child: Stack(
            clipBehavior: Clip.none,
            children: [
              if (c.isGlass) _buildAmbientGlows(c),

              // The OS home: a calm command centre for people and agents.
              Positioned(
                left: 0,
                top: topInset,
                width: desk.width,
                height: desk.height,
                child: TodayHome(
                  apps: launcherApps,
                  windows: mruWindows,
                  presence: session.presenceState,
                  unreadNotifications: session.unreadNotifications,
                  profileMenu: widget.profileMenu,
                  onOpenStage: _openStagePreview,
                  onOpenChat: () => _launchOrFocusApp('ino'),
                  onOpenApps: () => setState(() {
                    _popover = DesktopPopoverKind.none;
                    _allAppsOpen = true;
                  }),
                  onOpenSettings: () => _launchOrFocusApp('settings'),
                ),
              ),

              // Floating, Draggable, Resizable Acrylic Windows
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
                          child: _buildWindowViewHost(
                            spec,
                            keyPrefix: 'viewport',
                          ),
                        ),
                  ],
                ),
              ),

              // Ino Presence Layer (positioned over desktop area)
              if (session.smart)
                Positioned(
                  left: 0,
                  top: topInset,
                  width: desk.width,
                  height: desk.height,
                  child: _buildPresenceLayer(session),
                ),

              // Adaptive Glass OS Bar & Dock
              Positioned(
                left: 0,
                right: 0,
                top: isSplitTop ? 0 : null,
                bottom: isSplitTop
                    ? null
                    : (widget.barLayout == BarLayout.classicBottom ? 0 : 6),
                height: kOsBarHeight,
                child: OsBar(
                  barLayout: widget.barLayout,
                  stylePreset: widget.stylePreset,
                  appearanceMode: widget.appearanceMode,
                  appearanceMenuOpen: _popover == DesktopPopoverKind.appearance,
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
                    setState(() {
                      _popover = DesktopPopoverKind.none;
                      _allAppsOpen = false;
                    });
                    widget.onTogglePalette();
                  },
                  onToggleAllApps: () {
                    setState(() {
                      _popover = DesktopPopoverKind.none;
                      _allAppsOpen = !_allAppsOpen;
                    });
                  },
                  onToggleShowDesktop: () {
                    setState(() {
                      _popover = DesktopPopoverKind.none;
                      _allAppsOpen = false;
                    });
                    wc.toggleShowDesktop();
                  },
                  onOpenAppearanceMenu: () =>
                      _togglePopover(DesktopPopoverKind.appearance),
                  onLaunchApp: (appId) {
                    setState(() {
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
                    if (_barTooltipLabel != label ||
                        _barTooltipAnchorX != anchorX) {
                      setState(() {
                        _barTooltipLabel = label;
                        _barTooltipAnchorX = anchorX;
                      });
                    }
                  },
                  onOpenSettings: () {
                    setState(() => _popover = DesktopPopoverKind.none);
                    _launchOrFocusApp('settings');
                  },
                  onOpenCompute: () =>
                      _togglePopover(DesktopPopoverKind.tokens),
                  onOpenNotifications: () =>
                      _togglePopover(DesktopPopoverKind.notifications),
                  onOpenClock: () => _togglePopover(DesktopPopoverKind.clock),
                ),
              ),

              if (hasFloatingSplitDock)
                Positioned(
                  left: 0,
                  right: 0,
                  bottom: 6,
                  height: kOsBarHeight,
                  child: Center(
                    child: OsFloatingDock(
                      apps: launcherApps,
                      openAppIds: openAppIds,
                      focusedAppId: topWindow?.appId,
                      onLaunchApp: (appId) {
                        setState(() {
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
                        if (_barTooltipLabel != label ||
                            _barTooltipAnchorX != anchorX) {
                          setState(() {
                            _barTooltipLabel = label;
                            _barTooltipAnchorX = anchorX;
                          });
                        }
                      },
                    ),
                  ),
                ),

              // Hover Tooltip Above OsBar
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

              // Unified Desktop Chrome Overlays (Popovers, Alt+` Switcher,
              // All Apps, Live Theme Studio, and Day-0 Guest Chrome)
              Positioned.fill(
                child: DesktopChromeOverlayHost(
                  popover: _popover == DesktopPopoverKind.none
                      ? null
                      : DesktopPopoverOverlayConfig(
                          kind: _popover,
                          screen: size,
                          barLayout: widget.barLayout,
                          anchorX: _popoverAnchorX,
                          appearancePreset: widget.stylePreset,
                          appearanceMode: widget.appearanceMode,
                          onSelectAppearancePreset: (preset) {
                            setState(() => _popover = DesktopPopoverKind.none);
                            widget.onSelectPreset(preset);
                          },
                          onSelectAppearanceMode: (mode) {
                            setState(() => _popover = DesktopPopoverKind.none);
                            widget.onSelectThemeMode?.call(mode);
                          },
                          onOpenAppearanceSettings: () {
                            setState(() => _popover = DesktopPopoverKind.none);
                            _launchOrFocusApp(
                              'settings',
                              settingsSection: 'desktop',
                            );
                          },
                          dockAppId: _dockMenuAppId,
                          dockAppTitle: _dockMenuAppId == null
                              ? null
                              : session.titleForAppId(_dockMenuAppId!),
                          computeSummary: session.computeSummary,
                          computeLoading: session.computeLoading,
                          backdropTop:
                              isSplitTop &&
                                  _popover != DesktopPopoverKind.dockMenu
                              ? kOsBarHeight
                              : 0,
                          backdropBottom:
                              isSplitTop &&
                                  _popover != DesktopPopoverKind.dockMenu
                              ? 0
                              : kOsBarHeight,
                          notificationsCount: session.unreadNotifications,
                          notifications: session.notifications,
                          notificationsLoaded: session.notificationsLoaded,
                          notificationsLoading: session.notificationsLoading,
                          pinnedAppIds: pinnedAppIds,
                          windows: wc.windowSummaries(pinnedAppIds),
                          onClose: () => setState(
                            () => _popover = DesktopPopoverKind.none,
                          ),
                          onOpenSettings: () {
                            final targetApp = _dockMenuAppId;
                            setState(() => _popover = DesktopPopoverKind.none);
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
                              _launchOrFocusApp(
                                'settings',
                                settingsSection: 'billing',
                              );
                            }
                          },
                          onMarkNotificationRead: session.markNotificationRead,
                          onMarkAllNotificationsRead:
                              session.markAllNotificationsRead,
                          onClearNotifications: session.clearNotifications,
                          onFocusWindow: wc.focusWindowById,
                          onNewWindowForApp: _launchOrFocusApp,
                          onTogglePinApp: (appId) =>
                              wc.togglePinApp(appId, pinnedAppIds),
                          onQuitApp: (appId) =>
                              unawaited(session.closeApp(appId)),
                        ),
                  windowSwitcher: _switcherOpen && orderedWindows.isNotEmpty
                      ? DesktopWindowSwitcherConfig(
                          windows: wc.windowSummaries(pinnedAppIds),
                          selectedIndex: _switcherIndex,
                          onSelectWindow: (summary) {
                            setState(() => _switcherOpen = false);
                            wc.focusWindowById(summary.windowId);
                          },
                          onCancel: () => setState(() => _switcherOpen = false),
                        )
                      : null,
                  allAppsOpen: _allAppsOpen,
                  launcherApps: launcherApps,
                  onCloseAllApps: () => setState(() => _allAppsOpen = false),
                  onLaunchApp: (appId) {
                    setState(() => _allAppsOpen = false);
                    _launchOrFocusApp(appId);
                  },
                  // The expanded desktop docks the guest chip into the OS bar.
                ),
              ),
            ],
          ),
        );
      },
    );
  }
}
