import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart' hide Focus;
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../workspace/app_surface_factory.dart';
import '../workspace/chat/chat_workspace_controller.dart';
import '../workspace/chat/chat_workspace_window.dart';
import '../workspace/friends/friends_controller.dart';
import '../workspace/shell_activation_router.dart';
import 'companion/host_tray_and_orb_controller.dart';
import 'companion/host_voice_action_bridge.dart';
import 'windowing/host_window_manager.dart';

part 'host_chat_first_shell_parts.dart';

class HostChatFirstShell extends StatefulWidget {
  const HostChatFirstShell({
    super.key,
    required this.activationRouter,
    required this.onTogglePalette,
    this.windowManager,
    this.trayController,
    this.voiceBridge,
    this.chatController,
    this.onNewChatSession,
    this.initialGlobalHotkey,
    this.updateReadyPill,
    this.restorePreviousWindowsOnStartup = false,
    this.isGuest = false,
    this.onOpenProfile,
    this.onDownloadApps,
    this.onSaveBrain,
    this.onSignOut,
    this.onSelectBrain,
  });

  final ShellActivationRouter activationRouter;
  final VoidCallback onTogglePalette;
  final HostWindowManager? windowManager;
  final HostTrayAndOrbController? trayController;
  final HostVoiceActionBridge? voiceBridge;
  final ChatWorkspaceController? chatController;
  final VoidCallback? onNewChatSession;
  final String? initialGlobalHotkey;
  final Widget? updateReadyPill;
  final bool restorePreviousWindowsOnStartup;
  final bool isGuest;
  final VoidCallback? onOpenProfile;
  final VoidCallback? onDownloadApps;
  final VoidCallback? onSaveBrain;
  final VoidCallback? onSignOut;
  final Future<void> Function(String brainId)? onSelectBrain;

  @override
  State<HostChatFirstShell> createState() => HostChatFirstShellState();
}

class HostChatFirstShellState extends State<HostChatFirstShell> {
  late BrainSessionController _session;
  late final HostWindowManager _windowManager;
  late final bool _ownsWindowManager;
  late final HostTrayAndOrbController _trayController;
  late final bool _ownsTrayController;
  late final HostVoiceActionBridge _voiceBridge;
  late final bool _ownsVoiceBridge;
  late final DesktopActivationDelegate _delegate;

  ChatWorkspaceMode _chatMode = ChatWorkspaceMode.thread;
  String? _chatThreadId;
  FriendsTab? _chatFriendsTab;
  int _chatNavigationNonce = 0;

  bool get _isMac => defaultTargetPlatform == TargetPlatform.macOS;

  @override
  void initState() {
    super.initState();
    _initWindowAndTrayControllers();
    _initActivationDelegate();
    widget.activationRouter.attachDesktop(_delegate);
  }

  void _initWindowAndTrayControllers() {
    _ownsWindowManager = widget.windowManager == null;
    _windowManager =
        widget.windowManager ??
        HostWindowManager(
          restorePreviousWindowsOnStartup:
              widget.restorePreviousWindowsOnStartup,
        );
    _ownsTrayController = widget.trayController == null;
    _trayController = widget.trayController ?? _createDefaultTrayController();
    _ownsVoiceBridge = widget.voiceBridge == null;
    _voiceBridge =
        widget.voiceBridge ??
        HostVoiceActionBridge(
          trayController: _trayController,
          windowManager: _windowManager,
        );
    final hotkey = widget.initialGlobalHotkey;
    if (hotkey != null && hotkey.trim().isNotEmpty) {
      unawaited(_trayController.setGlobalHotkey(hotkey));
    }
    unawaited(_trayController.hydrateFromCache());
  }

  HostTrayAndOrbController _createDefaultTrayController() =>
      HostTrayAndOrbController(
        onStartVoiceRecord: () => unawaited(_voiceBridge.toggleVoiceSession()),
        onOpenChat: _focusPrimaryChat,
        onOpenConsole: widget.onTogglePalette,
        onOpenSettings: _openNativeSettings,
        onCompanionOrbToggled: (on) =>
            unawaited(_session.setCompanionEnabled(on)),
        onSwitchMascot: (id) => unawaited(_session.setCompanionMascot(id)),
        onDeepLink: (uri) => unawaited(handleDeepLink(uri)),
        onWebBridgeReady: _handleWebBridgeReady,
      );

  void _initActivationDelegate() {
    _delegate = DesktopActivationDelegate(
      findOpenWindow: _findOpenProjection,
      focusWindow: _focusWindowFromDelegate,
      openApp: _openAppFromDelegate,
      onShowDesktopCleared: () {},
      onWindowNavigated: ({windowId, appId}) {},
      requestShellOperation: (app, operation, input) async {
        await _session.requestApp(app, operation, input);
      },
      onChatNavigate: _handleChatNavigate,
    );
  }

  DesktopWindowProjection? _findOpenProjection(String appId) {
    final spec = _windowManager.findOpenWindow(appId);
    if (spec == null) return null;
    return DesktopWindowProjection(
      id: spec.windowId,
      appId: spec.appId,
      title: spec.title,
      viewportUri: spec.viewportUri,
      activeTabId: spec.windowId,
    );
  }

  void _focusWindowFromDelegate(DesktopWindowProjection win) {
    if (HostWindowManager.isPrimaryChatApp(win.appId)) return;
    unawaited(
      _windowManager.openOrFocusApp(
        appId: win.appId,
        title: win.title,
        viewportUri: win.viewportUri,
      ),
    );
  }

  Future<void> _openAppFromDelegate(String appId) async {
    if (appId.toLowerCase().startsWith('os://window/open')) {
      final width = mounted ? MediaQuery.sizeOf(context).width : 1440.0;
      await _windowManager.openWindowOpenUri(
        appId,
        preferSplitPane: width >= _windowManager.splitPaneMinWidth,
        onFocusPrimaryChat: _focusPrimaryChat,
      );
      return;
    }
    if (HostWindowManager.isPrimaryChatApp(appId)) return;
    final width = mounted ? MediaQuery.sizeOf(context).width : 1440.0;
    final preferSplit =
        width >= _windowManager.splitPaneMinWidth &&
        HostWindowManager.isLightweightSplitApp(appId);
    await _windowManager.openOrFocusApp(
      appId: appId,
      preferSplitPane: preferSplit,
    );
  }

  void _handleChatNavigate({
    required String mode,
    String? threadId,
    String? section,
  }) {
    if (!mounted) return;
    setState(() {
      _chatMode = switch (mode) {
        'people' => ChatWorkspaceMode.people,
        'history' => ChatWorkspaceMode.history,
        _ => ChatWorkspaceMode.thread,
      };
      _chatThreadId = threadId;
      _chatFriendsTab = section == 'requests'
          ? FriendsTab.requests
          : section == 'codes'
          ? FriendsTab.codes
          : FriendsTab.connected;
      _chatNavigationNonce++;
    });
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final nextSession = BrainSessionScope.of(context);
    if (!identical(_sessionOrNull, nextSession)) {
      _sessionOrNull?.removeListener(_onSessionChanged);
      _session = nextSession;
      _sessionOrNull = nextSession;
      _session.addListener(_onSessionChanged);
      _syncProjection();
    }
  }

  BrainSessionController? _sessionOrNull;

  void _onSessionChanged() => _syncProjection();

  void _syncProjection() {
    final projection = _session.projection;
    final width = mounted ? MediaQuery.sizeOf(context).width : 1440.0;
    unawaited(
      _windowManager.syncFromProjection(
        projection,
        allowSplitPane: width >= _windowManager.splitPaneMinWidth,
      ),
    );
    if (projection != null) {
      unawaited(
        _trayController.applyFromKernel(
          mascotId: projection.companionMascotId,
          enabled: projection.companionOrbEnabled,
        ),
      );
    }
  }

  @override
  void dispose() {
    widget.activationRouter.detachDesktop(_delegate);
    _sessionOrNull?.removeListener(_onSessionChanged);
    if (_ownsVoiceBridge) _voiceBridge.dispose();
    if (_ownsWindowManager) _windowManager.dispose();
    if (_ownsTrayController) _trayController.dispose();
    super.dispose();
  }

  Future<void> handleDeepLink(Uri uri) async {
    final scheme = uri.scheme.toLowerCase();
    if (scheme == 'os') {
      final width = mounted ? MediaQuery.sizeOf(context).width : 1440.0;
      await _windowManager.openWindowOpenUri(
        uri.toString(),
        preferSplitPane: width >= _windowManager.splitPaneMinWidth,
        onFocusPrimaryChat: _focusPrimaryChat,
      );
      return;
    }
    if (scheme != 'intochat') return;
    final persona = uri.queryParameters['persona'];
    if (persona != null && persona.trim().isNotEmpty) {
      await _trayController.setMascot(persona);
    }
    switch (uri.host.toLowerCase()) {
      case 'voice':
        await _voiceBridge.startVoiceSession(mascotId: persona);
      case 'chat':
        _focusPrimaryChat();
    }
  }

  void _openNativeSettings() => unawaited(
    _windowManager.openOrFocusApp(appId: 'settings', forceNativeWindow: true),
  );

  void _openNativeApiKeys() {
    final brain = _session.brainId.isNotEmpty
        ? _session.brainId
        : _windowManager.brainId;
    unawaited(
      _windowManager.openOrFocusApp(
        appId: 'settings',
        viewportUri: '$brain/apps/settings?section=keys',
        forceNativeWindow: true,
      ),
    );
  }

  void _handleWebBridgeReady(String windowId) {
    _windowManager.markWebBridgeReady(windowId);
    _windowManager.consumePendingDocument(windowId);
  }

  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return CallbackShortcuts(
      bindings: _buildShortcuts(),
      child: Focus(
        autofocus: true,
        child: ColoredBox(
          key: const ValueKey('host-chat-first-shell'),
          color: c.surface,
          child: ListenableBuilder(
            listenable: _windowManager,
            builder: (context, _) => _buildShellBody(c),
          ),
        ),
      ),
    );
  }
}
