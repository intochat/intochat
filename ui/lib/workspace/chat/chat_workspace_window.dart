import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/calls/calls.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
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

part 'chat_workspace_window_layout.dart';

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
    this.callGateway,
    this.initialMode = ChatWorkspaceMode.thread,
    this.initialThreadId,
    this.initialFriendsTab,
    this.navigationNonce = 0,
    this.spacesV2Enabled = const bool.fromEnvironment(
      'INTOCHATOS_SPACES_V2',
      defaultValue: false,
    ),
    this.isGuest = false,
    this.onOpenSettings,
    this.onOpenApiKeys,
    this.onOpenPalette,
    this.onOpenProfile,
    this.onDownloadApps,
    this.onSaveBrain,
    this.onSignOut,
    this.onSelectBrain,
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
  final CallGateway? callGateway;
  final ChatWorkspaceMode initialMode;
  final String? initialThreadId;
  final FriendsTab? initialFriendsTab;
  final int navigationNonce;
  final bool spacesV2Enabled;
  final bool isGuest;
  final VoidCallback? onOpenSettings;
  final VoidCallback? onOpenApiKeys;
  final VoidCallback? onOpenPalette;
  final VoidCallback? onOpenProfile;
  final VoidCallback? onDownloadApps;
  final VoidCallback? onSaveBrain;
  final VoidCallback? onSignOut;
  final Future<void> Function(String brainId)? onSelectBrain;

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
    _initChatController();
    _initSpacesController();
    _initCallCoordinator();
  }

  void _initChatController() {
    if (widget.controller != null) {
      _controller = widget.controller!;
      _ownsController = false;
      if (_controller.activeThreadId == null && !_controller.loadingShelf) {
        unawaited(_controller.initialize());
      }
      return;
    }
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

  void _initSpacesController() {
    if (widget.spacesController != null) {
      _spacesController = widget.spacesController!;
      _ownsSpacesController = false;
      if (_spacesController.spaces.isEmpty) {
        unawaited(_spacesController.initialize());
      }
      return;
    }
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
    if (widget.spacesV2Enabled) {
      unawaited(_spacesController.initialize());
    }
  }

  void _initCallCoordinator() {
    if (widget.callCoordinator != null) {
      _callCoordinator = widget.callCoordinator!;
      _ownsCallCoordinator = false;
      return;
    }
    _callCoordinator = ChatCallCoordinator(
      session: widget.session,
      callGateway: widget.callGateway,
    );
    _ownsCallCoordinator = true;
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

  void _setNarrowDrawerOpen(bool open) {
    setState(() => _narrowDrawerOpen = open);
  }

  @override
  void dispose() {
    if (_ownsCallCoordinator) _callCoordinator.dispose();
    if (_ownsSpacesController) _spacesController.dispose();
    if (_ownsController) _controller.dispose();
    super.dispose();
  }

  Future<T?> _showChatDialog<T>(Widget dialog) => showGeneralDialog<T>(
    context: context,
    barrierDismissible: true,
    barrierLabel: 'Dismiss',
    barrierColor: UiColors.of(context).scrim,
    pageBuilder: (_, _, _) => Center(child: dialog),
  );

  Future<void> _openCreateRoomSheet() async {
    final result =
        await _showChatDialog<
          ({String title, bool includeIno, List<String> memberAccounts})
        >(CreateRoomDialog(friends: _controller.friends.friends));
    if (result == null || !mounted) return;
    await _controller.createRoom(
      result.title,
      memberAccounts: result.memberAccounts,
      includeIno: result.includeIno,
    );
  }

  Future<void> _openRenameDialog(ChatShelfThreadDto thread) async {
    final nextTitle = await _showChatDialog<String>(
      RenameThreadDialog(initialTitle: thread.title),
    );
    if (nextTitle == null || nextTitle.trim().isEmpty || !mounted) return;
    await _controller.renameThread(thread.threadId, nextTitle.trim());
  }

  Future<void> _openCreateOrJoinSpaceDialog() async {
    final res = await _showChatDialog<({bool join, String value})>(
      const CreateOrJoinSpaceDialog(),
    );
    if (res == null || !mounted) return;
    if (res.join) {
      await _spacesController.joinSpace(res.value);
    } else {
      await _spacesController.createSpace(res.value);
    }
  }

  Future<void> _openCreateChannelDialog(String? categoryId) async {
    final res = await _showChatDialog<({String name, SpaceChannelKind kind})>(
      CreateSpaceChannelDialog(categoryId: categoryId),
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
}
