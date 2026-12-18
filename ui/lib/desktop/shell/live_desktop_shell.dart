import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../src/browser/ino_browser_panel.dart';
import '../../workspace/chat/chat_workspace_controller.dart';
import '../../workspace/chat/chat_workspace_window.dart';
import '../../workspace/codebase/codebase_workspace_window.dart';
import '../../workspace/files/files_workspace_window.dart';
import '../../workspace/friends/friends_controller.dart';
import '../../workspace/media/media_gallery_window.dart';
import '../../workspace/shell_activation_router.dart';
import 'compact_places.dart';
import 'desktop_adaptive_shell.dart';
import '../bar/desktop_overlays.dart';
import '../guest/guest_status_pill.dart';
import '../windowing/desktop_window_controller.dart';
import 'empty_home.dart';
import '../bar/os_bar.dart';
import '../security/sovereign_lock_overlay.dart';
import 'presence_layer.dart';
import '../windowing/window_frame.dart';

/// Live Desktop OS Shell & Floating Acrylic Window Manager backed by
/// [DesktopShellProjection], [BrainSessionScope], [DesktopWindowController],
/// and [ShellActivationRouter].
class LiveDesktopShell extends StatefulWidget {
  const LiveDesktopShell({
    super.key,
    required this.barLayout,
    this.desktopTone = DesktopTone.cream,
    this.showBarNotifications = true,
    this.showBarCompute = true,
    this.showBarClock = true,
    required this.paletteOpen,
    required this.onTogglePalette,
    required this.onCycleBarLayout,
    this.onOpenCompute,
    this.profileMenu,
    this.isGuest,
    this.isEphemeral,
    this.guestRemaining,
    this.onSaveBrain,
    this.activationRouter,
    this.navigationCoordinator,
    this.windowController,
    this.sovereignHardware,
  });

  final BarLayout barLayout;
  final DesktopTone desktopTone;
  final bool showBarNotifications;
  final bool showBarCompute;
  final bool showBarClock;
  final bool paletteOpen;
  final VoidCallback onTogglePalette;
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

  /// Optional shared cross-surface [NavigationCoordinator] (`⌘[`, `⌘]`, `⌘K`, `Esc`).
  final NavigationCoordinator? navigationCoordinator;

  /// Optional Sovereign hardware & lock-screen controller (defaults to [SovereignHardwareController.instance]).
  final SovereignHardwareController? sovereignHardware;

  @override
  State<LiveDesktopShell> createState() => _LiveDesktopShellState();
}

class _LiveDesktopShellState extends State<LiveDesktopShell> {
  DesktopWindowController? _windowController;
  bool _ownsWindowController = false;
  NavigationCoordinator? _localNavigationCoordinator;
  ShellActivationRouter? _localRouter;
  ShellActivationRouter? _attachedRouter;
  DesktopActivationDelegate? _desktopDelegate;
  BrainSessionController? _attachedSession;

  NavigationCoordinator get _navigation =>
      widget.navigationCoordinator ??
      (_localNavigationCoordinator ??= NavigationCoordinator(
        onFocusWindow: (target) async {
          if (_router.isRecordingNavigation) return;
          await _router.launchOrFocusApp(target, recordHistory: false);
        },
        onNavigate: (entry) async {
          if (_router.isRecordingEntry(entry)) return;
          final uri = entry.targetUri;
          if (uri.startsWith('os://')) {
            await _router.activate(
              OpenWindowActivation(uri: uri),
              recordHistory: false,
            );
          } else {
            await _router.launchOrFocusApp(uri, recordHistory: false);
          }
        },
      ));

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
  SovereignHardwareController get _hardware =>
      widget.sovereignHardware ?? SovereignHardwareController.instance;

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
    _hardware.addListener(_onHardwareChanged);
    unawaited(_hardware.initializeIfSovereign());
  }

  void _onHardwareChanged() {
    if (!mounted) return;
    if (_hardware.isLocked) {
      _popover = DesktopPopoverKind.none;
      _allAppsOpen = false;
      _switcherOpen = false;
    }
    setState(() {});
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
    if (oldWidget.sovereignHardware != widget.sovereignHardware) {
      (oldWidget.sovereignHardware ?? SovereignHardwareController.instance)
          .removeListener(_onHardwareChanged);
      _hardware.addListener(_onHardwareChanged);
    }
    if (oldWidget.activationRouter != widget.activationRouter) {
      _syncRouterAttachment(session);
    }
  }

  void _syncRouterAttachment(BrainSessionController session) {
    final targetRouter =
        widget.activationRouter ??
        (_localRouter ??= ShellActivationRouter(
          navigationCoordinator: _navigation,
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
    _hardware.removeListener(_onHardwareChanged);
    if (_attachedRouter != null && _desktopDelegate != null) {
      _attachedRouter!.detachDesktop(_desktopDelegate!);
    }
    _attachedRouter = null;
    _desktopDelegate = null;
    _attachedSession?.enableDesktopSession(false, notify: false);
    _attachedSession = null;
    _localNavigationCoordinator?.dispose();
    _localNavigationCoordinator = null;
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
    if (normalized.isEmpty) return;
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
    // CRITICAL SECURITY GATE (#939): While SovereignLockOverlay is locked,
    // block all desktop window/palette/switcher keyboard shortcuts completely!
    if (_hardware.isLocked) return false;
    _hardware.recordUserActivity();
    final kb = HardwareKeyboard.instance;

    if (e is KeyDownEvent &&
        kb.isMetaPressed &&
        (e.physicalKey == PhysicalKeyboardKey.keyL ||
            e.logicalKey == LogicalKeyboardKey.keyL)) {
      if (_hardware.isAvailable) {
        unawaited(_hardware.lockSession());
        return true;
      }
    }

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
      if (_dismissTopOverlay()) return true;
    }

    if (e is KeyDownEvent &&
        e.logicalKey == LogicalKeyboardKey.slash &&
        !kb.isMetaPressed &&
        !kb.isControlPressed &&
        !kb.isAltPressed &&
        !widget.paletteOpen &&
        !_allAppsOpen &&
        _popover == DesktopPopoverKind.none) {
      final primaryFocus = FocusManager.instance.primaryFocus;
      final isTyping = primaryFocus?.context?.widget is EditableText;
      if (!isTyping) {
        widget.onTogglePalette();
        return true;
      }
    }

    return false;
  }

  bool _dismissTopOverlay() {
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
    if (spec.appId == 'codebase' || spec.appId == 'app.codebase') {
      return WindowStatusScope(
        onStatus: (status) => _windows.stateFor(spec.id)?.setAppStatus(status),
        child: CodebaseWorkspaceWindow(
          key: ValueKey('$keyPrefix:codebase:${spec.id}'),
          session: _session,
          viewportUri: spec.viewportUri,
          onOpenInoThread: (threadId) {
            _handleChatNavigate(mode: 'thread', threadId: threadId);
            _launchOrFocusApp('ino');
          },
          viewHostOverrides: ViewHostOverrides(
            onActivate: (activation) => unawaited(
              _router.activate(activation, sourceAppId: spec.appId),
            ),
          ),
        ),
      );
    }
    if (spec.appId == 'browser' || spec.appId == 'app.browser') {
      return WindowStatusScope(
        onStatus: (status) => _windows.stateFor(spec.id)?.setAppStatus(status),
        child: InoBrowserPanel(
          key: ValueKey('$keyPrefix:browser:${spec.id}'),
          apiBaseUrl:
              _session.client?.baseUri.toString() ?? 'http://127.0.0.1:5000',
        ),
      );
    }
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
          onOpenStudio: (studioId, docPath) =>
              _launchOrFocusApp(studioId, openInput: docPath),
        ),
      );
    }
    if (spec.appId == 'media' || spec.appId == 'app.media') {
      return WindowStatusScope(
        onStatus: (status) => _windows.stateFor(spec.id)?.setAppStatus(status),
        child: MediaGalleryWindow(
          key: ValueKey('$keyPrefix:media:${spec.id}'),
          session: _session,
          onOpenStudio: (studioId, docPath) =>
              _launchOrFocusApp(studioId, openInput: docPath),
          onRevealInFiles: (_) => _launchOrFocusApp('files'),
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

    // CRITICAL UI SECURITY INVARIANT (#939): When locked, do NOT keep WindowFrame
    // widgets mounted underneath an overlay—completely omit the workspace tree so
    // zero window nodes, buttons, or Semantics labels exist until hardware unlock!
    if (_hardware.isLocked) {
      return SovereignLockOverlay(
        controller: _hardware,
        brainLabel: session.brainId,
      );
    }

    final tokens = UiTokens.of(context);
    final barHeight = tokens.osBarHeight;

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
                      setState(() => _compactPlace = place),
                  onToggleShowDesktop: wc.toggleShowDesktop,
                  onFocusWindow: wc.focusWindowById,
                  onCloseWindow: wc.closeWindow,
                  onAutoArrange: () => wc.autoArrange(desk),
                  onTogglePalette: widget.onTogglePalette,
                  onSetAllAppsOpen: (open) =>
                      setState(() => _allAppsOpen = open),
                  onClearOverlays: _clearTransientOverlays,
                  guestChrome: guestChrome,
                  sovereignHardware: _hardware,
                );
              }

              return DecoratedBox(
                decoration: BoxDecoration(
                  color: c.desktopTone(widget.desktopTone),
                ),
                child: Stack(
                  clipBehavior: Clip.none,
                  children: [
                    if (c.isGlass) _buildAmbientGlows(c),

                    // The OS home: wallpaper, dock and open windows. One line to Ino.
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
                        onOpenApps: () => setState(() {
                          _popover = DesktopPopoverKind.none;
                          _allAppsOpen = true;
                        }),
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

                    // Ino Presence Layer (positioned over desktop area; suppressed in focusMode)
                    if (session.smart && !focusMode)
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
                          : (widget.barLayout == BarLayout.classicBottom
                                ? 0
                                : 6),
                      height: barHeight,
                      child: OsBar(
                        barLayout: widget.barLayout,
                        apps: launcherApps,
                        openAppIds: openAppIds,
                        focusedAppId: topWindow?.appId,
                        paletteOpen: widget.paletteOpen,
                        allAppsOpen: _allAppsOpen,
                        showingDesktop:
                            wc.showDesktopOnly || visibleWindows.isEmpty,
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
                        onLaunchApp: (appId) {
                          setState(() {
                            _popover = DesktopPopoverKind.none;
                            _allAppsOpen = false;
                          });
                          _launchOrFocusApp(appId);
                        },
                        onHoldToTalkChanged: (holding) {
                          if (holding) {
                            setState(() {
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
                          if (_barTooltipLabel != label ||
                              _barTooltipAnchorX != anchorX) {
                            setState(() {
                              _barTooltipLabel = label;
                              _barTooltipAnchorX = anchorX;
                            });
                          }
                        },
                        onOpenCompute: () =>
                            _togglePopover(DesktopPopoverKind.tokens),
                        onOpenNotifications: () =>
                            _togglePopover(DesktopPopoverKind.notifications),
                        onOpenClock: () =>
                            _togglePopover(DesktopPopoverKind.clock),
                        sovereignHardware: _hardware,
                        sovereignHardwareOpen:
                            _popover == DesktopPopoverKind.sovereignHardware,
                        onOpenSovereignHardware: () => _togglePopover(
                          DesktopPopoverKind.sovereignHardware,
                        ),
                        pinVaultStatus: projection.pinVault,
                      ),
                    ),

                    if (hasFloatingSplitDock)
                      Positioned(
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
                              setState(() {
                                _popover = DesktopPopoverKind.none;
                                _allAppsOpen = false;
                              });
                              _launchOrFocusApp(appId);
                            },
                            onSecondaryTapApp: (appId, globalPos) =>
                                _togglePopover(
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
                                dockAppId: _dockMenuAppId,
                                dockAppTitle: _dockMenuAppId == null
                                    ? null
                                    : session.titleForAppId(_dockMenuAppId!),
                                computeSummary: session.computeSummary,
                                computeLoading: session.computeLoading,
                                sovereignHardware: _hardware,
                                backdropTop:
                                    isSplitTop &&
                                        _popover != DesktopPopoverKind.dockMenu
                                    ? barHeight
                                    : 0,
                                backdropBottom:
                                    isSplitTop &&
                                        _popover != DesktopPopoverKind.dockMenu
                                    ? 0
                                    : barHeight,
                                notificationsCount: session.unreadNotifications,
                                notifications: session.notifications,
                                notificationsLoaded:
                                    session.notificationsLoaded,
                                notificationsLoading:
                                    session.notificationsLoading,
                                pinnedAppIds: pinnedAppIds,
                                windows: wc.windowSummaries(pinnedAppIds),
                                onClose: () => setState(
                                  () => _popover = DesktopPopoverKind.none,
                                ),
                                onOpenSettings: () {
                                  final targetApp = _dockMenuAppId;
                                  setState(
                                    () => _popover = DesktopPopoverKind.none,
                                  );
                                  if (targetApp != null &&
                                      targetApp.isNotEmpty) {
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
                                onMarkNotificationRead:
                                    session.markNotificationRead,
                                onMarkAllNotificationsRead:
                                    session.markAllNotificationsRead,
                                onClearNotifications:
                                    session.clearNotifications,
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
                        windowSwitcher:
                            _switcherOpen && orderedWindows.isNotEmpty
                            ? DesktopWindowSwitcherConfig(
                                windows: wc.windowSummaries(pinnedAppIds),
                                selectedIndex: _switcherIndex,
                                onSelectWindow: (summary) {
                                  setState(() => _switcherOpen = false);
                                  wc.focusWindowById(summary.windowId);
                                },
                                onCancel: () =>
                                    setState(() => _switcherOpen = false),
                              )
                            : null,
                        allAppsOpen: _allAppsOpen,
                        launcherApps: launcherApps,
                        onCloseAllApps: () =>
                            setState(() => _allAppsOpen = false),
                        onLaunchApp: (appId) {
                          setState(() => _allAppsOpen = false);
                          _launchOrFocusApp(appId);
                        },
                        onLaunchCreativeStudio: (studioId) {
                          setState(() => _allAppsOpen = false);
                          _launchOrFocusApp(studioId);
                        },
                        // The expanded desktop docks the guest chip into the OS bar.
                      ),
                    ),
                  ],
                ),
              );
            },
          ),
        ),
      ),
    );
  }
}
