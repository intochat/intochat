part of 'chat_workspace_window.dart';

extension _ChatWorkspaceWindowLayout on _ChatWorkspaceWindowState {
  Widget _buildResponsive(BuildContext context, UiColors c, double maxWidth) {
    final isNarrow = maxWidth < _ChatWorkspaceWindowState._sidebarBreakpoint;
    final spacesEnabled = widget.spacesV2Enabled;
    final isMyBrain = !spacesEnabled || _spacesController.isMyBrainMode;
    final sidebar = _buildSidebar(
      context,
      isNarrow: isNarrow,
      isMyBrain: isMyBrain,
    );
    final rail = spacesEnabled ? _buildSpaceRail() : null;
    return ColoredBox(
      key: const ValueKey('chat-workspace-window'),
      color: c.surfacePage,
      child: Stack(
        fit: StackFit.expand,
        children: [
          _buildResponsiveRow(
            isNarrow: isNarrow,
            spacesEnabled: spacesEnabled,
            isMyBrain: isMyBrain,
            rail: rail,
            sidebar: sidebar,
          ),
          if (isNarrow && _narrowDrawerOpen)
            ..._buildNarrowDrawer(c, rail: rail, sidebar: sidebar),
        ],
      ),
    );
  }

  Widget _buildResponsiveRow({
    required bool isNarrow,
    required bool spacesEnabled,
    required bool isMyBrain,
    required Widget? rail,
    required Widget sidebar,
  }) {
    final activeChannel = spacesEnabled
        ? _spacesController.activeChannel
        : null;
    return _buildMainRow(
      isNarrow: isNarrow,
      showDockedSidebar: !isNarrow && _controller.sidebarVisible,
      spacesEnabled: spacesEnabled,
      rail: rail,
      sidebar: sidebar,
      activeChannel: activeChannel,
      mainSurface: _buildMainSurface(
        isMyBrain: isMyBrain,
        activeChannel: activeChannel,
        showSidebarToggle: isNarrow || !_controller.sidebarVisible,
        toggleSidebar: () => _toggleSidebar(isNarrow),
      ),
    );
  }

  void _toggleSidebar(bool isNarrow) {
    if (isNarrow) {
      _setNarrowDrawerOpen(!_narrowDrawerOpen);
    } else {
      _controller.setSidebarVisible(true);
    }
  }

  Widget _buildSidebar(
    BuildContext context, {
    required bool isNarrow,
    required bool isMyBrain,
  }) {
    if (isMyBrain) {
      return ChatSidebar(
        controller: _controller,
        activeCallThreadId: _callCoordinator.activeCallThreadId,
        isGuest: widget.isGuest,
        onOpenSettings: widget.onOpenSettings,
        onOpenApiKeys: widget.onOpenApiKeys,
        onOpenPalette: widget.onOpenPalette,
        onOpenProfile: widget.onOpenProfile,
        onDownloadApps: widget.onDownloadApps,
        onSaveBrain: widget.onSaveBrain,
        onSignOut: widget.onSignOut,
        onSelectBrain: widget.onSelectBrain,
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
      );
    }
    return SpaceChannelSidebar(
      controller: _spacesController,
      onAddChannel: (catId) => unawaited(_openCreateChannelDialog(catId)),
      onCopyInvite: () => unawaited(_copySpaceInvite()),
      onToggleRightDrawer: _spacesController.toggleRightDrawer,
    );
  }

  Widget _buildSpaceRail() => SpaceRail(
    controller: _spacesController,
    myBrainUnreadCount: _controller.shelf.totalUnread,
    onCreateOrJoinSpace: () => unawaited(_openCreateOrJoinSpaceDialog()),
  );

  Widget _buildMainSurface({
    required bool isMyBrain,
    required SpaceChannelDto? activeChannel,
    required bool showSidebarToggle,
    required VoidCallback toggleSidebar,
  }) {
    if (!isMyBrain && activeChannel?.kind == SpaceChannelKind.feed) {
      return FeedChannelView(
        controller: _spacesController,
        onToggleRightDrawer: _spacesController.toggleRightDrawer,
      );
    }
    return switch (_controller.mode) {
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
      ChatWorkspaceMode.people => _buildPeopleSurface(
        showSidebarToggle: showSidebarToggle,
        toggleSidebar: toggleSidebar,
      ),
      ChatWorkspaceMode.history => _IntegratedSurface(
        title: 'History',
        showSidebarToggle: showSidebarToggle,
        onToggleSidebar: toggleSidebar,
        child: ChatHistoryView(controller: _controller),
      ),
    };
  }

  Widget _buildPeopleSurface({
    required bool showSidebarToggle,
    required VoidCallback toggleSidebar,
  }) => _IntegratedSurface(
    title: 'People & Friends',
    showSidebarToggle: showSidebarToggle,
    onToggleSidebar: toggleSidebar,
    child: FriendsPanelView(
      key: const ValueKey('chat-integrated-friends-panel'),
      controller: _controller.friends,
      onOpenThread: (f) => unawaited(_controller.openOrCreateDm(f)),
      onStartAudioCall: (f) => unawaited(_startFriendCall(f, video: false)),
      onStartVideoCall: (f) => unawaited(_startFriendCall(f, video: true)),
    ),
  );

  Widget _buildMainRow({
    required bool isNarrow,
    required bool showDockedSidebar,
    required bool spacesEnabled,
    required Widget? rail,
    required Widget sidebar,
    required SpaceChannelDto? activeChannel,
    required Widget mainSurface,
  }) => Row(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      if (!isNarrow && rail != null) rail,
      if (showDockedSidebar) sidebar,
      Expanded(
        child: UiFadeThroughTransition(
          contentKey: (
            spacesEnabled ? _spacesController.activeSpaceId : null,
            activeChannel?.channelId,
            _controller.mode,
          ),
          child: mainSurface,
        ),
      ),
      if (!isNarrow && spacesEnabled && _spacesController.rightDrawerOpen)
        ChatRightDrawer(
          spacesController: _spacesController,
          chatController: _controller,
        ),
    ],
  );

  List<Widget> _buildNarrowDrawer(
    UiColors c, {
    required Widget? rail,
    required Widget sidebar,
  }) => [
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
        child: Row(children: [?rail, sidebar]),
      ),
    ),
  ];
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
        _buildHeader(c, tokens),
        Expanded(child: child),
      ],
    );
  }

  Widget _buildHeader(UiColors c, UiTokens tokens) => Container(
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
  );
}
