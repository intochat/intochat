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
import 'desktop_window_bridge.dart';

class ChatFirstShell extends StatefulWidget {
  const ChatFirstShell({
    super.key,
    required this.activationRouter,
    required this.onTogglePalette,
    this.desktopBridge = const DesktopWindowBridge(),
    this.chatController,
    this.onNewChatSession,
    this.updateReadyPill,
    this.isGuest = false,
    this.onOpenProfile,
    this.onDownloadApps,
    this.onSaveBrain,
    this.onSignOut,
    this.onSelectBrain,
  });

  final ShellActivationRouter activationRouter;
  final VoidCallback onTogglePalette;
  final DesktopWindowBridge desktopBridge;
  final ChatWorkspaceController? chatController;
  final VoidCallback? onNewChatSession;
  final Widget? updateReadyPill;
  final bool isGuest;
  final VoidCallback? onOpenProfile;
  final VoidCallback? onDownloadApps;
  final VoidCallback? onSaveBrain;
  final VoidCallback? onSignOut;
  final Future<void> Function(String brainId)? onSelectBrain;

  @override
  State<ChatFirstShell> createState() => ChatFirstShellState();
}

class ChatFirstShellState extends State<ChatFirstShell> {
  BrainSessionController? _session;
  late final DesktopActivationDelegate _delegate;

  DesktopWindowProjection? _splitPane;
  ChatWorkspaceMode _chatMode = ChatWorkspaceMode.thread;
  String? _chatThreadId;
  FriendsTab? _chatFriendsTab;
  int _chatNavigationNonce = 0;

  bool get _isMac => defaultTargetPlatform == TargetPlatform.macOS;
  String get _brainId =>
      (_session?.brainId.isNotEmpty ?? false) ? _session!.brainId : 'local';

  @override
  void initState() {
    super.initState();
    _delegate = DesktopActivationDelegate(
      findOpenWindow: (appId) =>
          _splitPane != null && _normalizeAppId(_splitPane!.appId) == _normalizeAppId(appId)
              ? _splitPane
              : null,
      focusWindow: (win) => unawaited(_openProjection(win)),
      openApp: _openAppById,
      onShowDesktopCleared: () {},
      onWindowNavigated: ({windowId, appId}) {},
      requestShellOperation: (app, operation, input) async {
        await _session?.requestApp(app, operation, input);
      },
      onChatNavigate: _handleChatNavigate,
    );
    widget.activationRouter.attachDesktop(_delegate);
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _session = BrainSessionScope.of(context);
  }

  @override
  void dispose() {
    widget.activationRouter.detachDesktop(_delegate);
    super.dispose();
  }

  static String _normalizeAppId(String raw) {
    final lower = raw.trim().toLowerCase();
    return lower.startsWith('app.') ? lower.substring(4) : lower;
  }

  static bool _isPrimaryChat(String appId) {
    final norm = _normalizeAppId(appId);
    return norm == 'ino' || norm == 'chat' || norm == 'friends';
  }

  Future<void> _openAppById(String rawAppId) async {
    final uri = Uri.tryParse(rawAppId.trim());
    final isOpenUri = uri != null &&
        uri.scheme.toLowerCase() == 'os' &&
        uri.host.toLowerCase() == 'window' &&
        uri.path == '/open';
    final norm = _normalizeAppId(
      isOpenUri ? (uri.queryParameters['app'] ?? '') : rawAppId,
    );
    if (norm.isEmpty || _isPrimaryChat(norm)) {
      _focusPrimaryChat();
      return;
    }
    final baseUri = AppSurfaceFactory.defaultViewportUriFor(
      norm,
      brainId: _brainId,
    );
    final doc = isOpenUri
        ? (uri.queryParameters['doc'] ?? uri.queryParameters['input'])?.trim()
        : null;
    final viewportUri =
        (doc != null && doc.isNotEmpty)
            ? '$baseUri?doc=${Uri.encodeQueryComponent(doc)}'
            : baseUri;
    await _openProjection(
      DesktopWindowProjection(
        id: 'split:$norm',
        appId: norm,
        title: norm,
        viewportUri: viewportUri,
        activeTabId: 'split:$norm',
      ),
    );
  }

  Future<void> _openProjection(
    DesktopWindowProjection target, {
    bool popOut = false,
  }) async {
    if (_isPrimaryChat(target.appId)) {
      _focusPrimaryChat();
      return;
    }
    if (popOut && !kIsWeb) {
      final opened = await widget.desktopBridge.openWindow(
        appId: target.appId,
        title: target.title,
        uri: target.viewportUri,
      );
      if (opened) {
        if (mounted) setState(() => _splitPane = null);
        return;
      }
    }
    if (mounted) setState(() => _splitPane = target);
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

  void _openSettings({String? section}) {
    final uri = section == null
        ? '$_brainId/apps/settings'
        : '$_brainId/apps/settings?section=$section';
    unawaited(
      _openProjection(
        DesktopWindowProjection(
          id: 'settings',
          appId: 'settings',
          title: 'Settings',
          viewportUri: uri,
          activeTabId: 'settings',
        ),
        popOut: !kIsWeb,
      ),
    );
  }

  Map<ShortcutActivator, VoidCallback> _buildShortcuts() => {
    SingleActivator(LogicalKeyboardKey.keyN, meta: _isMac, control: !_isMac):
        _triggerNewSession,
    SingleActivator(LogicalKeyboardKey.keyK, meta: _isMac, control: !_isMac):
        widget.onTogglePalette,
    SingleActivator(LogicalKeyboardKey.comma, meta: _isMac, control: !_isMac):
        _openSettings,
    SingleActivator(
      LogicalKeyboardKey.backslash,
      meta: _isMac,
      control: !_isMac,
    ): () {
      if (_splitPane != null) {
        setState(() => _splitPane = null);
      } else {
        unawaited(_openAppById('codebase'));
      }
    },
  };

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final session = _session ?? BrainSessionScope.of(context);
    final split = _splitPane;
    final body = Row(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Expanded(
          flex: split == null ? 1 : 3,
          child: ChatWorkspaceWindow(
            key: const ValueKey('host-primary-chat'),
            session: widget.chatController == null ? session : null,
            controller: widget.chatController,
            initialMode: _chatMode,
            initialThreadId: _chatThreadId,
            initialFriendsTab: _chatFriendsTab,
            navigationNonce: _chatNavigationNonce,
            spacesV2Enabled: false,
            isGuest: widget.isGuest,
            onOpenSettings: _openSettings,
            onOpenApiKeys: () => _openSettings(section: 'keys'),
            onOpenPalette: widget.onTogglePalette,
            onOpenProfile: widget.onOpenProfile,
            onDownloadApps: widget.onDownloadApps,
            onSaveBrain: widget.onSaveBrain,
            onSignOut: widget.onSignOut,
            onSelectBrain: widget.onSelectBrain,
          ),
        ),
        if (split != null) ...[
          Container(width: 1, color: c.borderHairline),
          Expanded(
            flex: 2,
            child: _SplitPaneFrame(
              projection: split,
              session: session,
              router: widget.activationRouter,
              showPopOut: !kIsWeb,
              onPopOut: () => unawaited(_openProjection(split, popOut: true)),
              onClose: () => setState(() => _splitPane = null),
            ),
          ),
        ],
      ],
    );

    final content = widget.updateReadyPill == null
        ? body
        : Stack(
            children: [
              body,
              Positioned(
                top: 12,
                right: 16,
                child: KeyedSubtree(
                  key: const ValueKey('host-update-ready-pill-slot'),
                  child: widget.updateReadyPill!,
                ),
              ),
            ],
          );

    return CallbackShortcuts(
      bindings: _buildShortcuts(),
      child: Focus(
        autofocus: true,
        child: ColoredBox(
          key: const ValueKey('host-chat-first-shell'),
          color: c.surface,
          child: content,
        ),
      ),
    );
  }
}

class _SplitPaneFrame extends StatelessWidget {
  const _SplitPaneFrame({
    required this.projection,
    required this.session,
    required this.router,
    required this.showPopOut,
    required this.onPopOut,
    required this.onClose,
  });

  final DesktopWindowProjection projection;
  final BrainSessionController session;
  final ShellActivationRouter router;
  final bool showPopOut;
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
                  projection.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
              ),
              if (showPopOut)
                TextButton.icon(
                  key: const ValueKey('host-split-pop-out'),
                  onPressed: onPopOut,
                  icon: Icon(LucideIcons.arrowUpRight, size: 14, color: c.accent),
                  label: Text(
                    'Pop Out',
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w500,
                      color: c.accent,
                    ),
                  ),
                ),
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
            windowId: projection.id,
            appId: projection.appId,
            viewportUri: projection.viewportUri,
            session: session,
            router: router,
            onLaunchApp: (appId, {openInput}) => unawaited(
              router.launchOrFocusApp(appId, openInput: openInput),
            ),
            keyPrefix: 'host-split',
          ),
        ),
      ],
    );
  }
}
