import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/calls/call_api.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/primitives/button.dart';
import '../../src/primitives/field.dart';
import '../../src/primitives/icon_button.dart';
import '../../src/theme/ui_colors.dart';
import '../../src/theme/ui_shadows.dart';
import '../../src/theme/ui_theme.dart';
import '../../src/theme/ui_tokens.dart';
import '../../src/widgets/voice/voice_mode_view.dart';
import '../friends/friends_client.dart';
import '../friends/friends_controller.dart';
import '../friends/friends_panel_view.dart';
import '../friends/friends_sheets.dart';
import 'chat_call_coordinator.dart';
import 'chat_history_view.dart';
import 'chat_sidebar.dart';
import 'chat_thread_view.dart';
import 'chat_workspace_client.dart';
import 'chat_workspace_controller.dart';

/// Unified native Warm Ink & Paper Chat & Friends window (`DESIGN.md §13` & `§15.7`).
///
/// Replaces the legacy SDUI Ino shell (`ViewHost`) with a direct gRPC-Web
/// workspace backed by [BrainChatWorkspaceClient] (`chat.workspace`/`default`)
/// and [BrainFriendsClient] (`friends`/`friends`).
class ChatWorkspaceWindow extends StatefulWidget {
  const ChatWorkspaceWindow({
    super.key,
    this.session,
    this.client,
    this.friendsClient,
    this.controller,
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
  final ChatWorkspaceController? controller;
  final ChatCallCoordinator? callCoordinator;
  final CallApi? callApi;
  final ChatWorkspaceMode initialMode;
  final String? initialThreadId;
  final FriendsTab? initialFriendsTab;

  /// Incremented by the shell router when focusing an already-open window with
  /// a new deep-link target (`initialMode` / `initialThreadId` / `initialFriendsTab`).
  final int navigationNonce;

  @override
  State<ChatWorkspaceWindow> createState() => _ChatWorkspaceWindowState();
}

class _ChatWorkspaceWindowState extends State<ChatWorkspaceWindow> {
  static const double _sidebarBreakpoint = 720;

  late final ChatWorkspaceController _controller;
  late final bool _ownsController;
  late final ChatCallCoordinator _callCoordinator;
  late final bool _ownsCallCoordinator;
  bool _narrowDrawerOpen = false;

  @override
  void initState() {
    super.initState();
    if (widget.controller != null) {
      _controller = widget.controller!;
      _ownsController = false;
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
    if (_ownsController) _controller.dispose();
    super.dispose();
  }

  Future<void> _openCreateRoomSheet() async {
    final result = await showDialog<({String title, bool includeIno})>(
      context: context,
      builder: (_) => const _CreateRoomDialog(),
    );
    if (result == null || !mounted) return;
    await _controller.createRoom(result.title, includeIno: result.includeIno);
  }

  Future<void> _openRenameDialog(ChatShelfThreadDto thread) async {
    final nextTitle = await showDialog<String>(
      context: context,
      builder: (_) => _RenameThreadDialog(initialTitle: thread.title),
    );
    if (nextTitle == null || nextTitle.trim().isEmpty || !mounted) return;
    await _controller.renameThread(thread.threadId, nextTitle.trim());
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
      listenable: Listenable.merge([_controller, _callCoordinator]),
      builder: (context, _) {
        return LayoutBuilder(
          builder: (context, constraints) {
            final isNarrow = constraints.maxWidth < _sidebarBreakpoint;
            final showDockedSidebar = !isNarrow && _controller.sidebarVisible;
            final showSidebarToggle = isNarrow || !_controller.sidebarVisible;

            final sidebar = ChatSidebar(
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
            );

            final mainSurface = switch (_controller.mode) {
              ChatWorkspaceMode.thread => ChatThreadView(
                controller: _controller,
                callCoordinator: _callCoordinator,
                showSidebarToggle: showSidebarToggle,
                onToggleSidebar: () {
                  if (isNarrow) {
                    setState(() => _narrowDrawerOpen = !_narrowDrawerOpen);
                  } else {
                    _controller.setSidebarVisible(true);
                  }
                },
                onRenameThread: (t) => unawaited(_openRenameDialog(t)),
              ),
              ChatWorkspaceMode.people => _IntegratedPeopleSurface(
                showSidebarToggle: showSidebarToggle,
                onToggleSidebar: () {
                  if (isNarrow) {
                    setState(() => _narrowDrawerOpen = !_narrowDrawerOpen);
                  } else {
                    _controller.setSidebarVisible(true);
                  }
                },
                child: FriendsPanelView(
                  key: const ValueKey('chat-integrated-friends-panel'),
                  controller: _controller.friends,
                  onOpenThread: (friend) =>
                      unawaited(_controller.openOrCreateDm(friend)),
                  onStartAudioCall: (friend) =>
                      unawaited(_startFriendCall(friend, video: false)),
                  onStartVideoCall: (friend) =>
                      unawaited(_startFriendCall(friend, video: true)),
                ),
              ),
              ChatWorkspaceMode.history => _IntegratedHistorySurface(
                showSidebarToggle: showSidebarToggle,
                onToggleSidebar: () {
                  if (isNarrow) {
                    setState(() => _narrowDrawerOpen = !_narrowDrawerOpen);
                  } else {
                    _controller.setSidebarVisible(true);
                  }
                },
                child: ChatHistoryView(controller: _controller),
              ),
            };

            final voiceSession = _callCoordinator.voiceSession;

            return ColoredBox(
              key: const ValueKey('chat-workspace-window'),
              color: c.surfacePage,
              child: Stack(
                fit: StackFit.expand,
                children: [
                  Row(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      if (showDockedSidebar) sidebar,
                      Expanded(child: mainSurface),
                    ],
                  ),
                  if (isNarrow && _narrowDrawerOpen) ...[
                    Positioned.fill(
                      child: GestureDetector(
                        onTap: () => setState(() => _narrowDrawerOpen = false),
                        child: ColoredBox(
                          color: c.surfaceInk.withValues(alpha: 0.35),
                        ),
                      ),
                    ),
                    Positioned(
                      left: 0,
                      top: 0,
                      bottom: 0,
                      child: Material(
                        color: UiColors.transparent,
                        elevation: 8,
                        child: sidebar,
                      ),
                    ),
                  ],
                  if (voiceSession != null)
                    Positioned.fill(
                      child: VoiceModeView(
                        key: ValueKey('chat-voice-mode:${voiceSession.threadId}'),
                        connect: voiceSession.connect,
                        mic: voiceSession.mic,
                        out: voiceSession.out,
                        callTitle: voiceSession.callTitle,
                        onClose: _callCoordinator.closeVoiceSession,
                      ),
                    ),
                ],
              ),
            );
          },
        );
      },
    );
  }
}

class _IntegratedPeopleSurface extends StatelessWidget {
  const _IntegratedPeopleSurface({
    required this.showSidebarToggle,
    required this.onToggleSidebar,
    required this.child,
  });

  final bool showSidebarToggle;
  final VoidCallback onToggleSidebar;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    if (!showSidebarToggle) return child;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          height: 44,
          padding: const EdgeInsets.symmetric(horizontal: 12),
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
              const SizedBox(width: 8),
              Text(
                'People & Friends',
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

class _IntegratedHistorySurface extends StatelessWidget {
  const _IntegratedHistorySurface({
    required this.showSidebarToggle,
    required this.onToggleSidebar,
    required this.child,
  });

  final bool showSidebarToggle;
  final VoidCallback onToggleSidebar;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    if (!showSidebarToggle) return child;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Container(
          height: 44,
          padding: const EdgeInsets.symmetric(horizontal: 12),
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
              const SizedBox(width: 8),
              Text(
                'History',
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

class _CreateRoomDialog extends StatefulWidget {
  const _CreateRoomDialog();

  @override
  State<_CreateRoomDialog> createState() => _CreateRoomDialogState();
}

class _CreateRoomDialogState extends State<_CreateRoomDialog> {
  final _titleCtrl = TextEditingController();
  bool _includeIno = true;

  @override
  void dispose() {
    _titleCtrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Dialog(
      backgroundColor: UiColors.transparent,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 460),
        child: Container(
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
            boxShadow: UiShadows.lg(c),
          ),
          padding: const EdgeInsets.all(20),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Text(
                'New encrypted room',
                style: UiType.displayStyle(
                  20,
                  weight: FontWeight.w700,
                  color: c.textStrong,
                ),
              ),
              const SizedBox(height: 14),
              UiMixField(
                key: const ValueKey('create-room-title-field'),
                label: 'Room name',
                controller: _titleCtrl,
                placeholder: 'Design sprint',
                autofocus: true,
              ),
              const SizedBox(height: 12),
              Row(
                children: [
                  Checkbox(
                    value: _includeIno,
                    onChanged: (v) => setState(() => _includeIno = v ?? true),
                  ),
                  Expanded(
                    child: Text(
                      'Include @Ino in this room',
                      style: UiType.textStyle(13.5, color: c.textBody),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 16),
              Row(
                mainAxisAlignment: MainAxisAlignment.end,
                children: [
                  UiMixButton.preset(
                    label: 'Cancel',
                    style: UiMixButtonStyle.secondary,
                    onPressed: () => Navigator.of(context).pop(),
                  ),
                  const SizedBox(width: 8),
                  UiMixButton.preset(
                    key: const ValueKey('create-room-submit-btn'),
                    label: 'Create room',
                    style: UiMixButtonStyle.primary,
                    onPressed: () {
                      final title = _titleCtrl.text.trim();
                      if (title.isEmpty) return;
                      Navigator.of(context).pop(
                        (title: title, includeIno: _includeIno),
                      );
                    },
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _RenameThreadDialog extends StatefulWidget {
  const _RenameThreadDialog({required this.initialTitle});

  final String initialTitle;

  @override
  State<_RenameThreadDialog> createState() => _RenameThreadDialogState();
}

class _RenameThreadDialogState extends State<_RenameThreadDialog> {
  late final TextEditingController _ctrl = TextEditingController(
    text: widget.initialTitle,
  );

  @override
  void dispose() {
    _ctrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Dialog(
      backgroundColor: UiColors.transparent,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 440),
        child: Container(
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
            boxShadow: UiShadows.lg(c),
          ),
          padding: const EdgeInsets.all(20),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Text(
                'Rename chat',
                style: UiType.displayStyle(
                  20,
                  weight: FontWeight.w700,
                  color: c.textStrong,
                ),
              ),
              const SizedBox(height: 14),
              UiMixField(
                key: const ValueKey('rename-chat-field'),
                label: 'Chat title',
                controller: _ctrl,
                autofocus: true,
              ),
              const SizedBox(height: 16),
              Row(
                mainAxisAlignment: MainAxisAlignment.end,
                children: [
                  UiMixButton.preset(
                    label: 'Cancel',
                    style: UiMixButtonStyle.secondary,
                    onPressed: () => Navigator.of(context).pop(),
                  ),
                  const SizedBox(width: 8),
                  UiMixButton.preset(
                    key: const ValueKey('rename-chat-submit-btn'),
                    label: 'Save',
                    style: UiMixButtonStyle.primary,
                    onPressed: () => Navigator.of(context).pop(_ctrl.text.trim()),
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}
