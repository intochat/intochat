part of 'chat_workspace_window.dart';

extension _ChatWorkspaceWindowLayout on _ChatWorkspaceWindowState {
  Widget _buildResponsive(BuildContext context, UiColors c, double maxWidth) {
    final isNarrow = maxWidth < _ChatWorkspaceWindowState._sidebarBreakpoint;
    final showDockedSidebar = !isNarrow && _controller.sidebarVisible;
    final showSidebarToggle = isNarrow || !_controller.sidebarVisible;
    final isMyBrain = _spacesController.isMyBrainMode;
    final activeChannel = _spacesController.activeChannel;

    final sidebar = isMyBrain
        ? ChatSidebar(
            controller: _controller,
            activeCallThreadId: _callCoordinator.activeCallThreadId,
            onHideSidebar: () {
              if (isNarrow) {
                _setNarrowDrawerOpen(false);
              } else {
                _controller.setSidebarVisible(false);
              }
            },
            onAddFriend: () => unawaited(
              showAddFriendSheet(context, controller: _controller.friends),
            ),
            onCreateRoom: () => unawaited(_openCreateRoomSheet()),
          )
        : SpaceChannelSidebar(
            controller: _spacesController,
            onAddChannel: (catId) => unawaited(_openCreateChannelDialog(catId)),
            onCopyInvite: () => unawaited(_copySpaceInvite()),
            onToggleRightDrawer: _spacesController.toggleRightDrawer,
          );

    void toggleSidebar() {
      if (isNarrow) {
        _setNarrowDrawerOpen(!_narrowDrawerOpen);
      } else {
        _controller.setSidebarVisible(true);
      }
    }

    final Widget mainSurface;
    if (!isMyBrain && activeChannel?.kind == SpaceChannelKind.feed) {
      mainSurface = FeedChannelView(
        controller: _spacesController,
        onToggleRightDrawer: _spacesController.toggleRightDrawer,
      );
    } else {
      mainSurface = switch (_controller.mode) {
        ChatWorkspaceMode.thread => ChatThreadView(
          controller: _controller,
          callCoordinator: _callCoordinator,
          session: widget.session,
          showSidebarToggle: showSidebarToggle,
          onToggleSidebar: toggleSidebar,
          onRenameThread: (t) => unawaited(_openRenameDialog(t)),
          spaceMembers: _spacesController.activeSpace?.members ?? const [],
          onOpenSubThread: _spacesController.openSubThread,
          isSkillEmbedInstalled: _spacesController.isSkillInstalled,
          onInstallSkillEmbed: (e) =>
              _spacesController.markSkillInstalled(e.targetId ?? e.title),
        ),
        ChatWorkspaceMode.people => _IntegratedSurface(
          title: 'People & Friends',
          showSidebarToggle: showSidebarToggle,
          onToggleSidebar: toggleSidebar,
          child: FriendsPanelView(
            key: const ValueKey('chat-integrated-friends-panel'),
            controller: _controller.friends,
            onOpenThread: (f) => unawaited(_controller.openOrCreateDm(f)),
            onStartAudioCall: (f) =>
                unawaited(_startFriendCall(f, video: false)),
            onStartVideoCall: (f) =>
                unawaited(_startFriendCall(f, video: true)),
          ),
        ),
        ChatWorkspaceMode.history => _IntegratedSurface(
          title: 'History',
          showSidebarToggle: showSidebarToggle,
          onToggleSidebar: toggleSidebar,
          child: ChatHistoryView(controller: _controller),
        ),
      };
    }

    final rail = SpaceRail(
      controller: _spacesController,
      myBrainUnreadCount: _controller.shelf.totalUnread,
      onCreateOrJoinSpace: () => unawaited(_openCreateOrJoinSpaceDialog()),
    );

    return ColoredBox(
      key: const ValueKey('chat-workspace-window'),
      color: c.surfacePage,
      child: Stack(
        fit: StackFit.expand,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              if (!isNarrow) rail,
              if (showDockedSidebar) sidebar,
              Expanded(
                child: UiFadeThroughTransition(
                  contentKey: (
                    _spacesController.activeSpaceId,
                    activeChannel?.channelId,
                    _controller.mode,
                  ),
                  child: mainSurface,
                ),
              ),
              if (!isNarrow && _spacesController.rightDrawerOpen)
                ChatRightDrawer(
                  spacesController: _spacesController,
                  chatController: _controller,
                ),
            ],
          ),
          if (isNarrow && _narrowDrawerOpen) ...[
            Positioned.fill(
              child: GestureDetector(
                onTap: () => _setNarrowDrawerOpen(false),
                child: ColoredBox(color: c.scrim),
              ),
            ),
            Positioned(
              left: 0,
              top: 0,
              bottom: 0,
              child: DecoratedBox(
                decoration: BoxDecoration(boxShadow: UiShadows.md(c)),
                child: Row(children: [rail, sidebar]),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

class _IntegratedSurface extends StatelessWidget {
  const _IntegratedSurface({
    required this.title,
    required this.showSidebarToggle,
    required this.onToggleSidebar,
    required this.child,
  });

  final String title;
  final bool showSidebarToggle;
  final VoidCallback onToggleSidebar;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    if (!showSidebarToggle) return child;
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          height: 44,
          padding: EdgeInsets.symmetric(horizontal: tokens.p12),
          decoration: BoxDecoration(
            color: c.surfacePage,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              UiMixIconButton(
                icon: LucideIcons.panelLeftOpen,
                tooltip: 'Show sidebar',
                size: 28,
                iconSize: 15,
                onPressed: onToggleSidebar,
              ),
              SizedBox(width: tokens.p8),
              Text(
                title,
                style: UiType.textStyle(
                  14,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
            ],
          ),
        ),
        Expanded(child: child),
      ],
    );
  }
}
