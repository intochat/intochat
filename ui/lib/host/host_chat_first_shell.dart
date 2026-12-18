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

/// Native-First, Chat-First root shell for macOS, Windows, and Linux
/// (`ShellMode.hostOs`).
///
/// Opens directly into [ChatWorkspaceWindow] with zero `OsBar`, zero fake
/// `WindowFrame` chrome, and zero `EmptyHome` splash screen. Secondary studios
/// and apps spawn as real native OS windows via [HostWindowManager], while
/// lightweight `screen.dynamic/*` previews can dock in the optional right
/// Workspace Split-Pane (`⌘\` / `Ctrl+\`) with 1-click `Pop Out to Window ↗`.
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
    _ownsWindowManager = widget.windowManager == null;
    _windowManager =
        widget.windowManager ??
        HostWindowManager(
          restorePreviousWindowsOnStartup:
              widget.restorePreviousWindowsOnStartup,
        );
    _ownsTrayController = widget.trayController == null;
    _trayController =
        widget.trayController ??
        HostTrayAndOrbController(
          onStartVoiceRecord: () =>
              unawaited(_voiceBridge.toggleVoiceSession()),
          onOpenChat: _focusPrimaryChat,
          onOpenConsole: widget.onTogglePalette,
          onOpenSettings: () => unawaited(
            _windowManager.openOrFocusApp(
              appId: 'settings',
              forceNativeWindow: true,
            ),
          ),
          onDeepLink: (uri) => unawaited(handleDeepLink(uri)),
        );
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

    _delegate = DesktopActivationDelegate(
      findOpenWindow: (appId) {
        final spec = _windowManager.findOpenWindow(appId);
        if (spec == null) return null;
        return DesktopWindowProjection(
          id: spec.windowId,
          appId: spec.appId,
          title: spec.title,
          viewportUri: spec.viewportUri,
          activeTabId: spec.windowId,
        );
      },
      focusWindow: (win) {
        if (HostWindowManager.isPrimaryChatApp(win.appId)) return;
        unawaited(
          _windowManager.openOrFocusApp(
            appId: win.appId,
            title: win.title,
            viewportUri: win.viewportUri,
          ),
        );
      },
      openApp: (appId) async {
        if (HostWindowManager.isPrimaryChatApp(appId)) return;
        final width = mounted ? MediaQuery.sizeOf(context).width : 1440.0;
        final preferSplit =
            width >= _windowManager.splitPaneMinWidth &&
            HostWindowManager.isLightweightSplitApp(appId);
        await _windowManager.openOrFocusApp(
          appId: appId,
          preferSplitPane: preferSplit,
        );
      },
      onShowDesktopCleared: () {},
      onWindowNavigated: ({windowId, appId}) {},
      requestShellOperation: (app, operation, input) async {
        await _session.requestApp(app, operation, input);
      },
      onChatNavigate: ({required mode, threadId, section}) {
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
      },
    );
    widget.activationRouter.attachDesktop(_delegate);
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

  void _onSessionChanged() {
    _syncProjection();
  }

  void _syncProjection() {
    final width = mounted ? MediaQuery.sizeOf(context).width : 1440.0;
    unawaited(
      _windowManager.syncFromProjection(
        _session.projection,
        allowSplitPane: width >= _windowManager.splitPaneMinWidth,
      ),
    );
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

  /// Handles `intochat://voice?persona=...` and `intochat://chat?persona=...`
  /// mobile/desktop deep-links.
  Future<void> handleDeepLink(Uri uri) async {
    if (uri.scheme.toLowerCase() != 'intochat') return;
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

  void _focusPrimaryChat() {
    if (!mounted) return;
    setState(() {
      _chatMode = ChatWorkspaceMode.thread;
      _chatNavigationNonce++;
    });
  }

  void _triggerNewSession() {
    if (widget.onNewChatSession != null) {
      widget.onNewChatSession!();
      return;
    }
    if (widget.chatController != null) {
      unawaited(widget.chatController!.createNewInoChat());
      return;
    }
    unawaited(
      widget.activationRouter.launchOrFocusApp('ino', operation: 'new_session'),
    );
  }

  void _toggleSplitPane() {
    final brain = _session.brainId.isNotEmpty
        ? _session.brainId
        : _windowManager.brainId;
    _windowManager.toggleSplitPane(
      defaultSpec: HostWindowSpec(
        windowId: 'split:codebase:default',
        appId: 'codebase',
        title: HostWindowManager.plainHumanTitleFor('codebase'),
        viewportUri: AppSurfaceFactory.defaultViewportUriFor(
          'codebase',
          brainId: brain,
        ),
        isSplitPane: true,
      ),
    );
  }

  Map<ShortcutActivator, VoidCallback> _buildShortcuts() => {
    SingleActivator(LogicalKeyboardKey.keyN, meta: _isMac, control: !_isMac):
        _triggerNewSession,
    SingleActivator(
      LogicalKeyboardKey.keyN,
      meta: _isMac,
      control: !_isMac,
      shift: true,
    ): () =>
        unawaited(_windowManager.openNewChatWindow()),
    SingleActivator(LogicalKeyboardKey.keyK, meta: _isMac, control: !_isMac):
        widget.onTogglePalette,
    SingleActivator(
      LogicalKeyboardKey.comma,
      meta: _isMac,
      control: !_isMac,
    ): () => unawaited(
      _windowManager.openOrFocusApp(appId: 'settings', forceNativeWindow: true),
    ),
    SingleActivator(
      LogicalKeyboardKey.backslash,
      meta: _isMac,
      control: !_isMac,
    ): _toggleSplitPane,
  };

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
            builder: (context, _) {
              final split = _windowManager.splitPaneWindow;
              final content = Row(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Expanded(
                    flex: split == null ? 1 : 3,
                    child: ChatWorkspaceWindow(
                      key: const ValueKey('host-primary-chat'),
                      session: widget.chatController == null ? _session : null,
                      controller: widget.chatController,
                      initialMode: _chatMode,
                      initialThreadId: _chatThreadId,
                      initialFriendsTab: _chatFriendsTab,
                      navigationNonce: _chatNavigationNonce,
                    ),
                  ),
                  if (split != null) ...[
                    Container(width: 1, color: c.borderHairline),
                    Expanded(
                      flex: 2,
                      child: _HostSplitPane(
                        spec: split,
                        session: _session,
                        router: widget.activationRouter,
                        onLaunchApp: (appId, {openInput}) => unawaited(
                          widget.activationRouter.launchOrFocusApp(
                            appId,
                            openInput: openInput,
                          ),
                        ),
                        onPopOut: () =>
                            unawaited(_windowManager.popOutSplitPane()),
                        onClose: _windowManager.closeSplitPane,
                      ),
                    ),
                  ],
                ],
              );
              final updatePill = widget.updateReadyPill;
              if (updatePill == null) return content;
              return Stack(
                children: [
                  content,
                  Positioned(
                    top: 12,
                    right: 16,
                    child: KeyedSubtree(
                      key: const ValueKey('host-update-ready-pill-slot'),
                      child: updatePill,
                    ),
                  ),
                ],
              );
            },
          ),
        ),
      ),
    );
  }
}

class _HostSplitPane extends StatelessWidget {
  const _HostSplitPane({
    required this.spec,
    required this.session,
    required this.router,
    required this.onLaunchApp,
    required this.onPopOut,
    required this.onClose,
  });

  final HostWindowSpec spec;
  final BrainSessionController session;
  final ShellActivationRouter router;
  final void Function(String appId, {String? openInput}) onLaunchApp;
  final VoidCallback onPopOut;
  final VoidCallback onClose;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      key: const ValueKey('host-workspace-split-pane'),
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          height: 44,
          padding: const EdgeInsets.symmetric(horizontal: 14),
          decoration: BoxDecoration(
            color: c.surfaceSunk,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              Expanded(
                child: Text(
                  spec.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              TextButton.icon(
                key: const ValueKey('host-split-pop-out'),
                onPressed: onPopOut,
                icon: Icon(LucideIcons.arrowUpRight, size: 14, color: c.accent),
                label: Text(
                  'Pop Out to Window',
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w500,
                    color: c.accent,
                  ),
                ),
              ),
              const SizedBox(width: 4),
              IconButton(
                key: const ValueKey('host-split-close'),
                tooltip: 'Close split pane',
                icon: Icon(LucideIcons.x, size: 16, color: c.textMuted),
                onPressed: onClose,
              ),
            ],
          ),
        ),
        Expanded(
          child: AppSurfaceFactory.build(
            windowId: spec.windowId,
            appId: spec.appId,
            viewportUri: spec.viewportUri,
            session: session,
            router: router,
            onLaunchApp: onLaunchApp,
            keyPrefix: 'host-split',
          ),
        ),
      ],
    );
  }
}
