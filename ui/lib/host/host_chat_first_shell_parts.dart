part of 'host_chat_first_shell.dart';

extension _HostChatFirstShellActions on HostChatFirstShellState {
  Widget _buildShellBody(UiColors c) {
    final split = _windowManager.splitPaneWindow;
    final content = Row(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Expanded(
          flex: split == null ? 1 : 3,
          child: _buildPrimaryChatWorkspace(),
        ),
        if (split != null) ...[
          Container(width: 1, color: c.borderHairline),
          Expanded(flex: 2, child: _buildSplitPaneWidget(split)),
        ],
      ],
    );
    return _wrapWithUpdatePill(content);
  }

  Widget _wrapWithUpdatePill(Widget content) {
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
  }

  Widget _buildPrimaryChatWorkspace() => ChatWorkspaceWindow(
    key: const ValueKey('host-primary-chat'),
    session: widget.chatController == null ? _session : null,
    controller: widget.chatController,
    initialMode: _chatMode,
    initialThreadId: _chatThreadId,
    initialFriendsTab: _chatFriendsTab,
    navigationNonce: _chatNavigationNonce,
    spacesV2Enabled: false,
    isGuest: widget.isGuest,
    onOpenSettings: _openNativeSettings,
    onOpenApiKeys: _openNativeApiKeys,
    onOpenPalette: widget.onTogglePalette,
    onOpenProfile: widget.onOpenProfile,
    onDownloadApps: widget.onDownloadApps,
    onSaveBrain: widget.onSaveBrain,
    onSignOut: widget.onSignOut,
    onSelectBrain: widget.onSelectBrain,
  );

  Widget _buildSplitPaneWidget(HostWindowSpec split) => _HostSplitPane(
    spec: split,
    session: _session,
    router: widget.activationRouter,
    onLaunchApp: (appId, {openInput}) => unawaited(
      widget.activationRouter.launchOrFocusApp(appId, openInput: openInput),
    ),
    onBridgeStatus: (windowId, status) {
      if (status != WindowAppStatus.none &&
          !_windowManager.isWebBridgeReady(windowId)) {
        _windowManager.markWebBridgeReady(windowId);
        _windowManager.consumePendingDocument(windowId);
      }
    },
    onPopOut: () => unawaited(_windowManager.popOutSplitPane()),
    onClose: _windowManager.closeSplitPane,
  );

  void _focusPrimaryChat() {
    if (!mounted) return;
    _rebuild(() {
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
    SingleActivator(LogicalKeyboardKey.comma, meta: _isMac, control: !_isMac):
        _openNativeSettings,
    SingleActivator(
      LogicalKeyboardKey.backslash,
      meta: _isMac,
      control: !_isMac,
    ): _toggleSplitPane,
  };
}

class _HostSplitPane extends StatelessWidget {
  const _HostSplitPane({
    required this.spec,
    required this.session,
    required this.router,
    required this.onLaunchApp,
    required this.onBridgeStatus,
    required this.onPopOut,
    required this.onClose,
  });

  final HostWindowSpec spec;
  final BrainSessionController session;
  final ShellActivationRouter router;
  final void Function(String appId, {String? openInput}) onLaunchApp;
  final void Function(String windowId, WindowAppStatus status) onBridgeStatus;
  final VoidCallback onPopOut;
  final VoidCallback onClose;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      key: const ValueKey('host-workspace-split-pane'),
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _buildHeader(c),
        Expanded(
          child: AppSurfaceFactory.build(
            windowId: spec.windowId,
            appId: spec.appId,
            viewportUri: spec.viewportUri,
            session: session,
            router: router,
            onLaunchApp: onLaunchApp,
            onStatus: (status) => onBridgeStatus(spec.windowId, status),
            keyPrefix: 'host-split',
          ),
        ),
      ],
    );
  }

  Widget _buildHeader(UiColors c) => Container(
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
  );
}
