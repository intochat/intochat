import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart' hide Focus;
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../workspace/app_surface_factory.dart';
import '../workspace/chat/chat_workspace_controller.dart';
import '../workspace/chat/chat_workspace_window.dart';
import '../workspace/shell_activation_router.dart';
import 'chat_first_shell.dart';

class _LiveWindow {
  _LiveWindow({required this.id, required this.appId, required this.title, required this.viewportUri, required this.rect});

  final String id, appId, title, viewportUri;
  Rect rect;
  bool minimized = false, maximized = false;

  DesktopWindowProjection toProjection() => DesktopWindowProjection(
    id: id, appId: appId, title: title, viewportUri: viewportUri, activeTabId: id,
  );
}

class LiveDesktopShell extends StatefulWidget {
  const LiveDesktopShell({
    super.key,
    required this.activationRouter,
    required this.onTogglePalette,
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
  final ChatWorkspaceController? chatController;
  final VoidCallback? onNewChatSession;
  final Widget? updateReadyPill;
  final bool isGuest;
  final VoidCallback? onOpenProfile, onDownloadApps, onSaveBrain, onSignOut;
  final Future<void> Function(String brainId)? onSelectBrain;

  @override
  State<LiveDesktopShell> createState() => _LiveDesktopShellState();
}

class _LiveDesktopShellState extends State<LiveDesktopShell> {
  BrainSessionController? _session;
  late final DesktopActivationDelegate _delegate;
  final List<_LiveWindow> _windows = [];
  String? _focusedId;

  bool get _isMac => defaultTargetPlatform == TargetPlatform.macOS;
  String get _brainId =>
      (_session?.brainId.isNotEmpty ?? false) ? _session!.brainId : 'local';

  @override
  void initState() {
    super.initState();
    _windows.add(_LiveWindow(
      id: 'win:ino', appId: 'ino', title: 'IntoChat',
      viewportUri: 'local/apps/ino', rect: const Rect.fromLTWH(48, 36, 680, 520),
    ));
    _focusedId = 'win:ino';
    _delegate = DesktopActivationDelegate(
      findOpenWindow: (appId) => _findByApp(appId)?.toProjection(),
      focusWindow: (win) => _focusById(win.id),
      openApp: _openAppById,
      onShowDesktopCleared: () {},
      onWindowNavigated: ({windowId, appId}) {},
      requestShellOperation: (app, op, input) async => await _session?.requestApp(app, op, input),
      onChatNavigate: ({required mode, threadId, section}) => _focusById('win:ino'),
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

  static String _norm(String raw) =>
      raw.trim().toLowerCase().replaceFirst(RegExp(r'^app\.'), '');

  _LiveWindow? _findByApp(String raw) {
    final norm = _norm(raw);
    for (final w in _windows) {
      if (_norm(w.appId) == norm) return w;
    }
    return null;
  }

  Future<void> _openAppById(String rawAppId) async {
    final norm = _norm(rawAppId);
    if (norm.isEmpty) return;
    final existing = _findByApp(norm);
    if (existing != null) return _focusById(existing.id);
    final offset = (_windows.length % 5) * 28.0;
    final win = _LiveWindow(
      id: 'win:$norm',
      appId: norm,
      title: formatAppTitle(norm),
      viewportUri: AppSurfaceFactory.defaultViewportUriFor(norm, brainId: _brainId),
      rect: Rect.fromLTWH(84 + offset, 56 + offset, 640, 480),
    );
    if (!mounted) return;
    setState(() {
      _windows.add(win);
      _focusedId = win.id;
    });
  }

  void _focusById(String id) {
    final idx = _windows.indexWhere((w) => w.id == id);
    if (idx < 0 || !mounted) return;
    setState(() {
      final win = _windows.removeAt(idx)..minimized = false;
      _windows.add(win);
      _focusedId = win.id;
    });
  }

  void _cycleFocus() {
    final visible = _windows.where((w) => !w.minimized).toList();
    if (visible.length >= 2) _focusById(visible.first.id);
  }

  void _closeWindow(String id) {
    if (!mounted) return;
    setState(() {
      _windows.removeWhere((w) => w.id == id);
      if (_focusedId == id) _focusedId = _windows.isNotEmpty ? _windows.last.id : null;
    });
  }

  Widget _buildBody(_LiveWindow win, BrainSessionController session) {
    if (_norm(win.appId) == 'ino' || _norm(win.appId) == 'chat') {
      return ChatWorkspaceWindow(
        key: ValueKey('live-chat:${win.id}'),
        session: widget.chatController == null ? session : null,
        controller: widget.chatController,
        spacesV2Enabled: false,
        isGuest: widget.isGuest,
        onOpenSettings: ({section}) => unawaited(_openAppById('settings')),
        onOpenApiKeys: () => unawaited(_openAppById('settings')),
        onOpenPalette: widget.onTogglePalette,
        onOpenProfile: widget.onOpenProfile,
        onDownloadApps: widget.onDownloadApps,
        onSaveBrain: widget.onSaveBrain,
        onSignOut: widget.onSignOut,
        onSelectBrain: widget.onSelectBrain,
      );
    }
    return AppSurfaceFactory.build(
      windowId: win.id,
      appId: win.appId,
      viewportUri: win.viewportUri,
      session: session,
      router: widget.activationRouter,
      onLaunchApp: (appId, {openInput}) =>
          unawaited(widget.activationRouter.launchOrFocusApp(appId, openInput: openInput)),
      keyPrefix: 'live-desktop',
    );
  }

  Widget _buildCard(_LiveWindow win, BrainSessionController session, UiColors c, UiTokens tokens, Size stage) {
    final focused = _focusedId == win.id;
    final rect = win.maximized ? Rect.fromLTWH(0, 0, stage.width, stage.height) : win.rect;
    return Positioned.fromRect(
      rect: rect,
      child: GestureDetector(
        onTapDown: (_) => _focusById(win.id),
        child: Container(
          key: ValueKey('live-window:${win.id}'),
          decoration: BoxDecoration(
            color: c.surface,
            borderRadius: BorderRadius.circular(win.maximized ? 0 : tokens.window),
            border: Border.all(
              color: focused ? c.accent : c.borderHairline,
              width: focused ? tokens.windowFocusBorder : tokens.windowBlurBorder,
            ),
          ),
          clipBehavior: Clip.antiAlias,
          child: Column(
            children: [
              GestureDetector(
                onPanUpdate: (d) { if (!win.maximized) setState(() => win.rect = win.rect.shift(d.delta)); },
                child: Container(
                  height: tokens.titleBarHeight,
                  padding: EdgeInsets.symmetric(horizontal: tokens.p10),
                  decoration: BoxDecoration(color: c.surfaceSunk, border: Border(bottom: BorderSide(color: c.borderHairline))),
                  child: Row(
                    children: [
                      Expanded(child: Text(win.title, maxLines: 1, overflow: TextOverflow.ellipsis, style: UiType.textStyle(12, weight: FontWeight.w600, color: c.textStrong))),
                      _winBtn(LucideIcons.minus, () => setState(() => win.minimized = true), c),
                      _winBtn(LucideIcons.square, () => setState(() => win.maximized = !win.maximized), c),
                      _winBtn(LucideIcons.x, () => _closeWindow(win.id), c),
                    ],
                  ),
                ),
              ),
              Expanded(child: _buildBody(win, session)),
            ],
          ),
        ),
      ),
    );
  }

  Widget _winBtn(IconData icon, VoidCallback onTap, UiColors c) => InkWell(
    onTap: onTap,
    child: Padding(padding: const EdgeInsets.all(4), child: Icon(icon, size: 13, color: c.textMuted)),
  );

  Widget _buildFocusMode(BrainSessionController session, UiColors c, UiTokens tokens) {
    final active = _windows.where((w) => w.id == _focusedId).firstOrNull ??
        (_windows.isNotEmpty ? _windows.last : null);
    return Column(
      children: [
        Container(
          key: const ValueKey('live-desktop-focus-bar'),
          height: tokens.osBarHeight,
          padding: EdgeInsets.symmetric(horizontal: tokens.p8),
          decoration: BoxDecoration(color: c.surfaceSunk, border: Border(bottom: BorderSide(color: c.borderHairline))),
          child: Row(
            children: [
              for (final w in _windows)
                Padding(
                  padding: EdgeInsets.only(right: tokens.p4),
                  child: TextButton(
                    onPressed: () => _focusById(w.id),
                    child: Text(
                      w.title,
                      style: UiType.textStyle(12, weight: w.id == active?.id ? FontWeight.w600 : FontWeight.w500, color: w.id == active?.id ? c.accent : c.textMuted),
                    ),
                  ),
                ),
            ],
          ),
        ),
        Expanded(child: active == null ? const SizedBox.shrink() : _buildBody(active, session)),
      ],
    );
  }

  Widget _buildDock(UiColors c, UiTokens tokens) {
    const items = [
      ('ino', 'IntoChat', LucideIcons.messageSquare),
      ('codebase', 'Codebase', LucideIcons.code2),
      ('settings', 'Settings', LucideIcons.settings),
    ];
    return Container(
      key: const ValueKey('live-desktop-dock'),
      height: tokens.osDockSlot + tokens.p8,
      padding: EdgeInsets.symmetric(horizontal: tokens.p12),
      decoration: BoxDecoration(color: c.surfaceSunk, border: Border(top: BorderSide(color: c.borderHairline))),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          for (final (appId, label, icon) in items)
            Padding(
              padding: EdgeInsets.symmetric(horizontal: tokens.p4),
              child: TextButton.icon(
                key: ValueKey('live-dock-$appId'),
                onPressed: () => unawaited(_openAppById(appId)),
                icon: Icon(icon, size: 15, color: c.textStrong),
                label: Text(label, style: UiType.textStyle(12, color: c.textStrong)),
              ),
            ),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final session = _session ?? BrainSessionScope.of(context);
    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.backquote, alt: true): _cycleFocus,
        SingleActivator(LogicalKeyboardKey.keyK, meta: _isMac, control: !_isMac): widget.onTogglePalette,
      },
      child: Focus(
        autofocus: true,
        child: ColoredBox(
          key: const ValueKey('host-live-desktop-shell'),
          color: c.surfaceSunk,
          child: LayoutBuilder(
            builder: (context, constraints) => constraints.maxWidth < 1024
                ? _buildFocusMode(session, c, tokens)
                : Column(
                    children: [
                      Expanded(
                        child: LayoutBuilder(
                          builder: (context, stage) => Stack(
                            children: [
                              for (final w in _windows)
                                if (!w.minimized) _buildCard(w, session, c, tokens, stage.biggest),
                            ],
                          ),
                        ),
                      ),
                      _buildDock(c, tokens),
                    ],
                  ),
          ),
        ),
      ),
    );
  }
}
