import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/calls/call_api.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import '../friends/friends_client.dart';
import '../friends/friends_controller.dart';
import '../friends/friends_panel_view.dart';
import '../friends/friends_sheets.dart';
import 'chat_call_coordinator.dart';
import 'chat_history_view.dart';
import 'chat_right_drawer.dart';
import 'chat_sidebar.dart';
import 'chat_thread_view.dart';
import 'chat_workspace_client.dart';
import 'chat_workspace_controller.dart';
import 'chat_workspace_dialogs.dart';
import 'feed_channel_view.dart';
import 'space_channel_sidebar.dart';
import 'space_rail.dart';
import 'spaces_client.dart';
import 'spaces_controller.dart';

/// Unified native Warm Ink & Paper Chat, Friends, and 4-zone IntoChat Spaces
/// window (`DESIGN.md §13` & `§15.7`).
class ChatWorkspaceWindow extends StatefulWidget {
  const ChatWorkspaceWindow({
    super.key,
    this.session,
    this.client,
    this.friendsClient,
    this.spacesClient,
    this.controller,
    this.spacesController,
    this.callCoordinator,
    this.callApi,
    this.initialMode = ChatWorkspaceMode.thread,
    this.initialThreadId,
    this.initialFriendsTab,
    this.navigationNonce = 0,
  }) : assert(
         session != null || client != null || controller != null,
         'Provide session, client, or controller.',
       );

  final BrainSessionController? session;
  final ChatWorkspaceClient? client;
  final FriendsClient? friendsClient;
  final SpacesClient? spacesClient;
  final ChatWorkspaceController? controller;
  final SpacesController? spacesController;
  final ChatCallCoordinator? callCoordinator;
  final CallApi? callApi;
  final ChatWorkspaceMode initialMode;
  final String? initialThreadId;
  final FriendsTab? initialFriendsTab;
  final int navigationNonce;

  @override
  State<ChatWorkspaceWindow> createState() => _ChatWorkspaceWindowState();
}

class _ChatWorkspaceWindowState extends State<ChatWorkspaceWindow> {
  static const double _sidebarBreakpoint = 720;

  late final ChatWorkspaceController _controller;
  late final bool _ownsController;
  late final SpacesController _spacesController;
  late final bool _ownsSpacesController;
  late final ChatCallCoordinator _callCoordinator;
  late final bool _ownsCallCoordinator;
  bool _narrowDrawerOpen = false;

  @override
  void initState() {
    super.initState();
    if (widget.controller != null) {
      _controller = widget.controller!;
      _ownsController = false;
      if (_controller.activeThreadId == null && !_controller.loadingShelf) {
        unawaited(_controller.initialize());
      }
    } else {
      final chatClient =
          widget.client ?? BrainChatWorkspaceClient(session: widget.session!);
      final fClient =
          widget.friendsClient ??
          (widget.session != null
              ? BrainFriendsClient(session: widget.session!)
              : null);
      _controller = ChatWorkspaceController(
        client: chatClient,
        friendsClient: fClient,
        initialMode: widget.initialMode,
        initialThreadId: widget.initialThreadId,
      );
      _ownsController = true;
      if (widget.initialFriendsTab != null) {
        _controller.friends.setTab(widget.initialFriendsTab!);
      }
      unawaited(_controller.initialize());
    }

    if (widget.spacesController != null) {
      _spacesController = widget.spacesController!;
      _ownsSpacesController = false;
      if (_spacesController.spaces.isEmpty) {
        unawaited(_spacesController.initialize());
      }
    } else {
      final sClient =
          widget.spacesClient ??
          (widget.session != null
              ? BrainSpacesClient(session: widget.session!)
              : const NoopSpacesClient());
      _spacesController = SpacesController(
        client: sClient,
        onSelectConversationThread: (threadId) =>
            _controller.selectThread(threadId),
      );
      _ownsSpacesController = true;
      unawaited(_spacesController.initialize());
    }

    if (widget.callCoordinator != null) {
      _callCoordinator = widget.callCoordinator!;
      _ownsCallCoordinator = false;
    } else {
      _callCoordinator = ChatCallCoordinator(
        session: widget.session,
        callApi: widget.callApi,
      );
      _ownsCallCoordinator = true;
    }
  }

  @override
  void didUpdateWidget(covariant ChatWorkspaceWindow oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.navigationNonce != oldWidget.navigationNonce) {
      _applyExternalNavigation();
    }
  }

  void _applyExternalNavigation() {
    _spacesController.selectMyBrain();
    switch (widget.initialMode) {
      case ChatWorkspaceMode.people:
        _controller.openPeople(tab: widget.initialFriendsTab);
      case ChatWorkspaceMode.history:
        unawaited(_controller.openHistory());
      case ChatWorkspaceMode.thread:
        final id = widget.initialThreadId;
        if (id != null && id.isNotEmpty) {
          unawaited(_controller.selectThread(id));
        }
    }
  }

  @override
  void dispose() {
    if (_ownsCallCoordinator) _callCoordinator.dispose();
    if (_ownsSpacesController) _spacesController.dispose();
    if (_ownsController) _controller.dispose();
    super.dispose();
  }

  Future<void> _openCreateRoomSheet() async {
    final result =
        await showDialog<
          ({String title, bool includeIno, List<String> memberAccounts})
        >(
          context: context,
          builder: (_) =>
              CreateRoomDialog(friends: _controller.friends.friends),
        );
    if (result == null || !mounted) return;
    await _controller.createRoom(
      result.title,
      memberAccounts: result.memberAccounts,
      includeIno: result.includeIno,
    );
  }

  Future<void> _openRenameDialog(ChatShelfThreadDto thread) async {
    final nextTitle = await showDialog<String>(
      context: context,
      builder: (_) => RenameThreadDialog(initialTitle: thread.title),
    );
    if (nextTitle == null || nextTitle.trim().isEmpty || !mounted) return;
    await _controller.renameThread(thread.threadId, nextTitle.trim());
  }

  Future<void> _openCreateOrJoinSpaceDialog() async {
    final res = await showDialog<({bool join, String value})>(
      context: context,
      builder: (_) => const CreateOrJoinSpaceDialog(),
    );
    if (res == null || !mounted) return;
    if (res.join) {
      await _spacesController.joinSpace(res.value);
    } else {
      await _spacesController.createSpace(res.value);
    }
  }

  Future<void> _openCreateChannelDialog(String? categoryId) async {
    final res = await showDialog<({String name, SpaceChannelKind kind})>(
      context: context,
      builder: (_) => CreateSpaceChannelDialog(categoryId: categoryId),
    );
    if (res == null || !mounted) return;
    await _spacesController.createChannel(
      res.name,
      res.kind,
      categoryId: categoryId,
    );
  }

  Future<void> _copySpaceInvite() async {
    final spaceId = _spacesController.activeSpaceId;
    if (spaceId == null) return;
    final uri = await _spacesController.client.createInviteUri(spaceId);
    if (uri.isNotEmpty) {
      await Clipboard.setData(ClipboardData(text: uri));
    }
  }

  Future<void> _startFriendCall(
    FriendEntryDto friend, {
    required bool video,
  }) async {
    final thread = await _controller.openOrCreateDm(friend);
    if (!mounted) return;
    final target =
        thread ??
        ChatShelfThreadDto(
          threadId: friend.directThreadId ?? friend.account,
          kind: ChatThreadKind.dm,
          title: friend.displayName,
          canCall: true,
        );
    await _callCoordinator.startCall(context, thread: target, video: video);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ListenableBuilder(
      listenable: Listenable.merge([
        _controller,
        _spacesController,
        _callCoordinator,
      ]),
      builder: (context, _) => LayoutBuilder(
        builder: (context, constraints) =>
            _buildResponsive(context, c, constraints.maxWidth),
      ),
    );
  }

  Widget _buildResponsive(BuildContext context, UiColors c, double maxWidth) {
    final isNarrow = maxWidth < _sidebarBreakpoint;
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
                setState(() => _narrowDrawerOpen = false);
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
        setState(() => _narrowDrawerOpen = !_narrowDrawerOpen);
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
                onTap: () => setState(() => _narrowDrawerOpen = false),
                child: ColoredBox(color: c.scrim),
              ),
            ),
            Positioned(
              left: 0,
              top: 0,
              bottom: 0,
              child: Material(
                color: UiColors.transparent,
                elevation: 8,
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
