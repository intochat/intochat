import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/chat/model_picker.dart';
import '../../src/core/io/picked_file_bytes.dart';
import '../../src/chat/widgets/chat_composer_widgets.dart';
import '../../src/chat/widgets/chat_empty_hero.dart';
import '../../src/chat/widgets/chat_entry_decorations.dart';
import '../../src/chat/widgets/chat_members_dialog.dart';
import '../../src/chat/widgets/chat_slash_menu.dart';
import '../../src/chat/widgets/chat_thread_composer_bar.dart';
import '../../src/chat/widgets/chat_thread_entry_tile.dart';
import '../../src/chat/widgets/chat_thread_header_bar.dart';
import '../../src/chat/widgets/chat_timeline_helpers.dart';
import '../../src/chat/widgets/interactive_chat_cards.dart';
import '../../src/chat/widgets/vibe_app_canvas_card.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/composition/shell_activation.dart';
import '../../src/primitives/feedback/friendly_error_banner.dart';
import '../../src/chat/patterns/patterns.dart';
import '../../src/chat/widgets/prompt_dock.dart';
import '../../src/nodes/node_context.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/chat/chat_helpers.dart';
import 'call_summary_card.dart';
import 'chat_call_coordinator.dart';
import 'chat_workspace_client.dart';
import 'chat_workspace_controller.dart';
import 'skill_bundle_card.dart';
import 'slash_command_composer.dart';
import 'spaces_client.dart';
import 'vibe_a2ui_helper.dart';
import '../vault/secure_credential_window.dart';

part 'chat_thread_view_actions.dart';
part 'chat_thread_view_composer.dart';
part 'chat_thread_view_timeline.dart';
part 'chat_thread_view_work.dart';

class ChatThreadView extends StatefulWidget {
  const ChatThreadView({
    super.key,
    required this.controller,
    required this.callCoordinator,
    required this.showSidebarToggle,
    required this.onToggleSidebar,
    required this.onRenameThread,
    this.session,
    this.uploadAttachment,
    this.transcribeAudio,
    this.dockedPrompt,
    this.spaceMembers = const [],
    this.onOpenSubThread,
    this.onInstallSkillEmbed,
    this.isSkillEmbedInstalled,
    this.onPinVibeApp,
    this.onForkVibeApp,
    this.onOpenVibeAppWindow,
  });

  final ChatWorkspaceController controller;
  final ChatCallCoordinator callCoordinator;
  final bool showSidebarToggle;
  final VoidCallback onToggleSidebar;
  final ValueChanged<ChatShelfThreadDto> onRenameThread;
  final BrainSessionController? session;
  final AttachmentUploader? uploadAttachment;
  final VoiceTranscriber? transcribeAudio;
  final DockedPromptComposer? dockedPrompt;
  final List<SpaceMemberDto> spaceMembers;
  final ValueChanged<String>? onOpenSubThread;
  final ValueChanged<RichEmbedDto>? onInstallSkillEmbed;
  final bool Function(String skillId)? isSkillEmbedInstalled;
  final ValueChanged<VibeA2UiSpec>? onPinVibeApp;
  final void Function(VibeA2UiSpec spec, String prompt)? onForkVibeApp;
  final ValueChanged<VibeA2UiSpec>? onOpenVibeAppWindow;

  @override
  State<ChatThreadView> createState() => _ChatThreadViewState();
}

class _ChatThreadViewState extends State<ChatThreadView> {
  final _composerCtrl = TextEditingController();
  final _composerFocus = FocusNode();
  final _scrollCtrl = ScrollController();
  final List<ChatAttachmentDto> _stagedAttachments = [];
  bool _composerFocused = false;
  bool _uploadingAttachment = false;
  StreamSubscription<Map<String, dynamic>>? _workProgressSub;
  bool _workActive = false;
  double? _workProgress;
  String? _workId;
  String? _workTitle;
  int _workDone = 0;
  int _workTotal = 0;
  bool _cancellingWork = false;
  String? _copiedEntryId;
  String? _lastThreadId;
  int _lastEntryCount = 0;
  int _lastStreamingLength = 0;
  bool _lastRunBusy = false;
  bool _chattingAboutPrompt = false;
  int _slashSelectedIndex = 0;
  String? _slashDismissedDraft;

  AttachmentUploader? get _uploader =>
      widget.uploadAttachment ?? widget.session?.uploadAttachment;
  VoiceTranscriber? get _transcriber =>
      widget.transcribeAudio ?? widget.session?.transcribe;
  bool get _canSend =>
      !_uploadingAttachment &&
      !widget.controller.sending &&
      (_composerCtrl.text.trim().isNotEmpty || _stagedAttachments.isNotEmpty);

  void _updateState(VoidCallback fn) => setState(fn);

  @override
  void initState() {
    super.initState();
    _syncScrollTracking(initial: true);
    widget.controller.addListener(_onControllerChanged);
    _composerCtrl.addListener(_onDraftChanged);
    _subscribeWorkProgress();
    _composerFocus.addListener(() {
      if (mounted && _composerFocused != _composerFocus.hasFocus) {
        setState(() => _composerFocused = _composerFocus.hasFocus);
      }
    });
  }

  @override
  void didUpdateWidget(covariant ChatThreadView oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.controller != widget.controller) {
      oldWidget.controller.removeListener(_onControllerChanged);
      _syncScrollTracking(initial: true);
      widget.controller.addListener(_onControllerChanged);
    }
    if (oldWidget.session != widget.session) _subscribeWorkProgress();
  }

  @override
  void dispose() {
    widget.controller.removeListener(_onControllerChanged);
    _composerCtrl.removeListener(_onDraftChanged);
    _composerCtrl.dispose();
    _composerFocus.dispose();
    _scrollCtrl.dispose();
    unawaited(_workProgressSub?.cancel());
    super.dispose();
  }

  (IconData, Color, String) _headerStatus(
    UiColors c,
    ChatThreadPageDto? page,
    ChatShelfThreadDto? thread,
  ) {
    if (widget.controller.isRunBusy) {
      return (LucideIcons.sparkles, c.working, 'Thinking…');
    }
    if (thread == null || thread.kind == ChatThreadKind.ino) {
      return (LucideIcons.sparkles, c.done, thread?.subtitle ?? 'Ready');
    }
    if (thread.kind == ChatThreadKind.room) {
      final members = thread.memberCount > 0
          ? '${thread.memberCount} members · Encrypted'
          : 'Encrypted room';
      return (LucideIcons.lock, c.done, members);
    }
    final status =
        page?.presence?.statusText ??
        (thread.online ? 'Online · Encrypted' : 'Encrypted');
    return (LucideIcons.lock, thread.online ? c.done : c.textMuted, status);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final ctrl = widget.controller;
    final page = ctrl.activeThread;
    final thread = page?.thread;
    final activeError = widget.callCoordinator.callError ?? ctrl.error;
    final isCallError = widget.callCoordinator.callError != null;
    final (statusIcon, statusColor, statusLabel) = _headerStatus(
      c,
      page,
      thread,
    );
    final canCall =
        (page?.canCall ?? thread?.canCall ?? false) && thread != null;

    return ColoredBox(
      key: const ValueKey('chat-thread-view'),
      color: c.surfacePage,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          ChatThreadHeaderBar(
            title: thread?.title ?? 'Ino',
            isInoThread: thread == null || thread.kind == ChatThreadKind.ino,
            trustPosture: thread?.trustPosture,
            showInoRoomOnlyChip:
                thread != null &&
                thread.kind == ChatThreadKind.room &&
                thread.includeIno,
            avatarUrl: thread?.avatarUrl,
            online: thread?.online ?? false,
            statusIcon: statusIcon,
            statusColor: statusColor,
            statusLabel: statusLabel,
            showSidebarToggle: widget.showSidebarToggle,
            onToggleSidebar: widget.onToggleSidebar,
            needsResponse: page?.blocked == true || widget.dockedPrompt != null,
            canCall: canCall,
            callStarting: widget.callCoordinator.starting,
            onVoiceCall: thread == null
                ? null
                : () => unawaited(
                    widget.callCoordinator.startCall(
                      context,
                      thread: thread,
                      video: false,
                    ),
                  ),
            onVideoCall: thread == null
                ? null
                : () => unawaited(
                    widget.callCoordinator.startCall(
                      context,
                      thread: thread,
                      video: true,
                    ),
                  ),
            hasThread: thread != null,
            pinned: thread?.pinned ?? false,
            onTogglePin: thread == null
                ? null
                : () => unawaited(ctrl.togglePin(thread)),
            canManageMembers:
                thread != null &&
                thread.kind == ChatThreadKind.room &&
                thread.isHost,
            canRename: page?.canRename ?? false,
            canArchive: page?.canArchive ?? false,
            canLeave: page?.canLeave ?? false,
            onMenuAction: thread == null
                ? null
                : (value) {
                    switch (value) {
                      case 'pin':
                        unawaited(ctrl.togglePin(thread));
                      case 'members':
                        unawaited(_openMembersSheet(thread, page));
                      case 'rename':
                        widget.onRenameThread(thread);
                      case 'archive':
                        unawaited(ctrl.archiveThread(thread.threadId));
                      case 'leave':
                        unawaited(ctrl.leaveThread(thread.threadId));
                    }
                  },
          ),
          if (thread != null &&
              thread.inCall &&
              widget.callCoordinator.activeCallThreadId != thread.threadId)
            ChatIncomingCallBanner(
              title: thread.title,
              starting: widget.callCoordinator.starting,
              onJoinVoice: () => unawaited(
                widget.callCoordinator.startCall(
                  context,
                  thread: thread,
                  video: false,
                ),
              ),
              onJoinVideo: () => unawaited(
                widget.callCoordinator.startCall(
                  context,
                  thread: thread,
                  video: true,
                ),
              ),
            ),
          if (activeError != null)
            FriendlyErrorBanner(
              key: const ValueKey('chat-thread-error-banner'),
              error: activeError,
              margin: const EdgeInsets.fromLTRB(16, 10, 16, 0),
              detailsTitle: isCallError
                  ? 'Call diagnostics'
                  : 'Chat diagnostics',
              onRetry: isCallError
                  ? null
                  : () => unawaited(ctrl.refreshActiveThread(silent: false)),
              onDismiss: isCallError
                  ? widget.callCoordinator.dismissError
                  : ctrl.dismissError,
            ),
          Expanded(child: _buildTimeline(context, page, thread)),
          _buildComposerDock(context, page, thread, canCall),
        ],
      ),
    );
  }
}
