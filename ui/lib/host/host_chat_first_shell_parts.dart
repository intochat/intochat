part of 'host_chat_first_shell.dart';

extension _HostChatFirstShellActions on HostChatFirstShellState {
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
