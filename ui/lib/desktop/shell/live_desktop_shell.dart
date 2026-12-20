import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../workspace/app_surface_factory.dart';
import '../../workspace/chat/chat_workspace_controller.dart';
import '../../workspace/friends/friends_controller.dart';
import '../../workspace/shell_activation_router.dart';
import '../bar/desktop_overlays.dart';
import '../bar/os_bar.dart';
import '../guest/guest_status_pill.dart';
import '../security/sovereign_lock_overlay.dart';
import '../windowing/desktop_window_controller.dart';
import '../windowing/window_frame.dart';
import 'compact_places.dart';
import 'desktop_adaptive_shell.dart';
import 'empty_home.dart';
import 'presence_layer.dart';

part 'live_desktop_shell_actions.dart';
part 'live_desktop_shell_chrome.dart';
part 'live_desktop_shell_layout.dart';
part 'live_desktop_shell_overlays.dart';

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
  final bool? isGuest;
  final bool? isEphemeral;
  final Duration? guestRemaining;
  final VoidCallback? onSaveBrain;
  final ShellActivationRouter? activationRouter;
  final DesktopWindowController? windowController;
  final NavigationCoordinator? navigationCoordinator;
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

  BrainSessionController get _session => BrainSessionScope.readOf(context)!;
  DesktopWindowController get _windows => _windowController!;
  ShellActivationRouter get _router => widget.activationRouter ?? _localRouter!;
  SovereignHardwareController get _hardware =>
      widget.sovereignHardware ?? SovereignHardwareController.instance;

  void _applyState(VoidCallback fn) {
    if (mounted) setState(fn);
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

  @override
  Widget build(BuildContext context) {
    final session = BrainSessionScope.of(context);
    final projection = session.projection;
    final c = UiColors.of(context);
    if (projection == null) {
      return _buildLoadingOrError(session, c);
    }
    return _buildDesktopBody(
      context,
      session: session,
      projection: projection,
      c: c,
    );
  }
}
