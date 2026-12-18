import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/chat/model_picker.dart';
import '../../src/chat/picked_file_bytes.dart';
import '../../src/chat/widgets/chat_composer_widgets.dart';
import '../../src/chat/widgets/chat_empty_hero.dart';
import '../../src/chat/widgets/chat_entry_decorations.dart';
import '../../src/chat/widgets/chat_members_dialog.dart';
import '../../src/chat/widgets/chat_slash_menu.dart';
import '../../src/chat/widgets/chat_thread_composer_bar.dart';
import '../../src/chat/widgets/chat_thread_entry_tile.dart';
import '../../src/chat/widgets/chat_thread_header_bar.dart';
import '../../src/chat/widgets/chat_timeline_helpers.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/composition/shell_activation.dart';
import '../../src/core/friendly_error_banner.dart';
import '../../src/design/patterns/patterns.dart';
import '../../src/design/stage/prompt_dock.dart';
import '../../src/nodes/node_context.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/widgets/voice/ui_voice_input.dart';
import '../../src/wire/wire.dart';
import 'call_summary_card.dart';
import 'chat_call_coordinator.dart';
import 'chat_workspace_client.dart';
import 'chat_workspace_controller.dart';
import 'skill_bundle_card.dart';
import 'slash_command_composer.dart';
import 'spaces_client.dart';

/// Native Warm Ink & Paper Chat thread surface (`DESIGN.md §13.3` & `§14`).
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

  void _resetWorkProgress() {
    _workActive = false;
    _workId = null;
    _workProgress = null;
    _workTitle = null;
    _workDone = 0;
    _workTotal = 0;
    _cancellingWork = false;
  }

  bool _matchesActiveThread(String convKey, String? activeId) =>
      activeId != null &&
      convKey.isNotEmpty &&
      (convKey == activeId || convKey == 'conversations/$activeId');

  void _applyWorkSnapshot(Map<String, dynamic> event) {
    final phase = event['phase'] as String? ?? '';
    final done = (event['done'] as num?)?.toInt() ?? 0;
    final total = (event['total'] as num?)?.toInt() ?? 0;
    final title = event['title'] as String?;
    final blockedPrompt = event['blockedPrompt'] as String?;
    if (phase == 'running' || phase == 'blocked') {
      _workActive = true;
      _workId = event['workId'] as String?;
      _workDone = done;
      _workTotal = total;
      _workProgress = phase == 'running'
          ? (total > 0 && done > 0 ? (done / total).clamp(0.0, 1.0) : null)
          : (total > 0 ? (done / total).clamp(0.0, 1.0) : 0.0);
      _workTitle = phase == 'blocked'
          ? (blockedPrompt != null && blockedPrompt.isNotEmpty
                ? 'Blocked: $blockedPrompt'
                : (title != null ? 'Blocked: $title' : 'Blocked'))
          : title;
    } else {
      _resetWorkProgress();
    }
  }

  Future<void> _cancelActiveWork() async {
    final session = widget.session;
    final workId = _workId;
    if (session == null ||
        workId == null ||
        workId.isEmpty ||
        _cancellingWork) {
      return;
    }
    setState(() => _cancellingWork = true);
    try {
      await session.callNeuron('ai.work', 'default', 'Cancel', [
        workId,
        'Stopped by user',
      ]);
      if (mounted) setState(_resetWorkProgress);
    } catch (_) {
      if (mounted) setState(() => _cancellingWork = false);
    }
  }

  Future<void> _hydrateActiveWork() async {
    final session = widget.session;
    final expectedThreadId = widget.controller.activeThreadId;
    if (session == null || expectedThreadId == null) {
      if (mounted && _workActive) setState(_resetWorkProgress);
      return;
    }
    try {
      final res = await session.callNeuron(
        'ai.work',
        'default',
        'List',
        const [],
      );
      if (!mounted || widget.controller.activeThreadId != expectedThreadId) {
        return;
      }
      final runs = res?['value'];
      if (runs is List) {
        for (var i = runs.length - 1; i >= 0; i--) {
          final item = runs[i];
          if (item is! Map) continue;
          final map = Map<String, dynamic>.from(item);
          final phase = map['phase'] as String? ?? '';
          if (_matchesActiveThread(
                map['conversationKey'] as String? ?? '',
                expectedThreadId,
              ) &&
              (phase == 'running' || phase == 'blocked')) {
            setState(() => _applyWorkSnapshot(map));
            return;
          }
        }
      }
      if (_workActive) setState(_resetWorkProgress);
    } catch (_) {}
  }

  void _subscribeWorkProgress() {
    unawaited(_workProgressSub?.cancel());
    _workProgressSub = null;
    final session = widget.session;
    if (session == null) {
      _resetWorkProgress();
      return;
    }
    unawaited(_hydrateActiveWork());
    _workProgressSub = session
        .watchSignal('ai.work', 'default', 'work.changed')
        .listen((event) {
          if (!mounted) return;
          final activeId = widget.controller.activeThreadId;
          final convKey = event['conversationKey'] as String? ?? '';
          if (activeId != null &&
              convKey.isNotEmpty &&
              !_matchesActiveThread(convKey, activeId)) {
            return;
          }
          setState(() => _applyWorkSnapshot(event));
        });
  }

  void _syncScrollTracking({bool initial = false}) {
    final ctrl = widget.controller;
    _lastThreadId = ctrl.activeThreadId;
    _lastEntryCount = ctrl.visibleEntries.length;
    _lastStreamingLength = ctrl.streamingBuffer.length;
    _lastRunBusy = ctrl.isRunBusy;
    if (initial && _lastEntryCount > 0) {
      _scrollToBottom(animated: false, force: true);
    }
  }

  void _onControllerChanged() {
    if (!mounted) return;
    final ctrl = widget.controller;
    final threadSwitched = ctrl.activeThreadId != _lastThreadId;
    final entriesGrew = ctrl.visibleEntries.length > _lastEntryCount;
    final busyStarted = ctrl.isRunBusy && !_lastRunBusy;
    final streamingGrew = ctrl.streamingBuffer.length > _lastStreamingLength;
    _lastThreadId = ctrl.activeThreadId;
    _lastEntryCount = ctrl.visibleEntries.length;
    _lastStreamingLength = ctrl.streamingBuffer.length;
    _lastRunBusy = ctrl.isRunBusy;
    if (threadSwitched) {
      _chattingAboutPrompt = false;
      _slashSelectedIndex = 0;
      _slashDismissedDraft = null;
      unawaited(_hydrateActiveWork());
      if (_lastEntryCount > 0) _scrollToBottom(animated: false, force: true);
    } else if (entriesGrew || busyStarted) {
      _scrollToBottom(animated: true);
    } else if (streamingGrew) {
      _scrollToBottom(animated: false);
    }
  }

  void _scrollToBottom({bool animated = true, bool force = false}) {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || !_scrollCtrl.hasClients) return;
      final pos = _scrollCtrl.position;
      if (!force && (pos.maxScrollExtent - pos.pixels) > 160) return;
      final duration = UiMotion.effectiveDuration(
        context,
        const Duration(milliseconds: 180),
      );
      if (animated && duration != Duration.zero) {
        unawaited(
          _scrollCtrl.animateTo(
            pos.maxScrollExtent,
            duration: duration,
            curve: Curves.easeOutCubic,
          ),
        );
      } else {
        _scrollCtrl.jumpTo(pos.maxScrollExtent);
      }
    });
  }

  void _onDraftChanged() {
    if (_slashDismissedDraft != null &&
        _composerCtrl.text != _slashDismissedDraft) {
      _slashDismissedDraft = null;
    }
    _slashSelectedIndex = 0;
    if (mounted) setState(() {});
  }

  void _executeSlashCommand(
    ChatSlashCommandItem item,
    ChatShelfThreadDto? thread,
  ) {
    _composerCtrl.clear();
    _slashDismissedDraft = null;
    switch (item.command) {
      case '/new':
        unawaited(widget.controller.createNewInoChat());
      case '/history':
        unawaited(widget.controller.openHistory());
      case '/friends':
        widget.controller.openPeople();
      case '/call' when thread != null:
        unawaited(
          widget.callCoordinator.startCall(
            context,
            thread: thread,
            video: false,
          ),
        );
      case '/video' when thread != null:
        unawaited(
          widget.callCoordinator.startCall(
            context,
            thread: thread,
            video: true,
          ),
        );
      case '/clear':
        unawaited(widget.controller.clearTodaySessions());
    }
  }

  void _submit() {
    if (!_canSend) return;
    final text = _composerCtrl.text.trim();
    final staged = List<ChatAttachmentDto>.unmodifiable(_stagedAttachments);
    _composerCtrl.clear();
    setState(() => _stagedAttachments.clear());
    unawaited(widget.controller.sendMessage(text, attachments: staged));
    _scrollToBottom(animated: true, force: true);
  }

  Future<void> _pickAndUploadAttachment() async {
    final uploader = _uploader;
    if (uploader == null || _uploadingAttachment) return;
    setState(() => _uploadingAttachment = true);
    try {
      final result = await OsFilePicker.pickFiles(
        context,
        withData: true,
        allowMultiple: true,
      );
      final files = result?.files;
      if (files == null || files.isEmpty || !mounted) return;
      for (final picked in files) {
        final bytes = await resolvePickedFileBytes(picked);
        if (bytes == null || bytes.isEmpty) continue;
        final uploaded = await uploader(
          bytes,
          picked.name,
          mediaType: mediaTypeForFileName(picked.name),
        );
        if (!mounted) return;
        setState(() {
          _stagedAttachments.add(
            ChatAttachmentDto(
              id: uploaded.id,
              kind: uploaded.kind,
              fileName: uploaded.fileName,
              mediaType: uploaded.mediaType,
              sizeBytes: uploaded.sizeBytes,
              url: uploaded.url,
              durationMs: uploaded.durationMs,
              transcript: uploaded.transcript,
            ),
          );
        });
      }
    } catch (e) {
      if (mounted) widget.controller.setError(e, action: 'attach this file');
    } finally {
      if (mounted) setState(() => _uploadingAttachment = false);
    }
  }

  void _appendTranscribedDraft(String transcript) {
    final next = appendChatDraftText(_composerCtrl.text, transcript);
    if (next == null) return;
    _composerCtrl.value = TextEditingValue(
      text: next,
      selection: TextSelection.collapsed(offset: next.length),
    );
    widget.controller.notifyComposerChanged(next);
    _composerFocus.requestFocus();
  }

  Future<void> _copyEntry(ChatEntryDto entry) async {
    await Clipboard.setData(ClipboardData(text: entry.text));
    if (!mounted) return;
    setState(() => _copiedEntryId = entry.id);
    Future<void>.delayed(const Duration(seconds: 2), () {
      if (mounted && _copiedEntryId == entry.id) {
        setState(() => _copiedEntryId = null);
      }
    });
  }

  Future<void> _openMembersSheet(
    ChatShelfThreadDto thread,
    ChatThreadPageDto? page,
  ) async {
    final members = page?.presence?.members ?? const <ChatPresenceMemberDto>[];
    final memberAccounts = {for (final m in members) m.account};
    final candidates = widget.controller.friends.friends
        .where((f) => !memberAccounts.contains(f.account))
        .map(
          (f) => ChatFriendCandidate(
            account: f.account,
            displayName: f.displayName,
            handle: f.handle,
            atHandle: f.atHandle,
          ),
        )
        .toList(growable: false);
    await showDialog<void>(
      context: context,
      builder: (_) => ChatMembersDialog(
        members: [
          for (final m in members)
            ChatMemberItem(
              account: m.account,
              displayName: m.displayName,
              isSelf: m.isSelf,
              isAgent: m.isAgent,
            ),
        ],
        candidates: candidates,
        onAddMembers: (accounts) =>
            widget.controller.addMembers(thread.threadId, accounts),
        onRemoveMember: (account) =>
            widget.controller.removeMember(thread.threadId, account),
      ),
    );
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

  List<Widget> _buildEmbeds(List<RichEmbedDto> embeds) => [
    for (final embed in embeds)
      SkillBundleCard(
        embed: embed,
        installed:
            widget.isSkillEmbedInstalled?.call(embed.targetId ?? embed.title) ??
            false,
        onInstall: widget.onInstallSkillEmbed,
      ),
  ];

  static UiGiTurnReceipt _toUiGiReceipt(GiTurnReceiptDto dto) =>
      UiGiTurnReceipt(
        turnId: dto.turnId,
        timestampUtc: dto.timestampUtc,
        usedSystemOneFastPath: dto.usedSystemOneFastPath,
        executionPath: dto.executionPath,
        decisionGateMode: dto.decisionGateMode,
        activeVennHeadId: dto.activeVennHeadId,
        selectedRoute: dto.selectedRoute,
        confidence: dto.confidence,
        gateLatencyMs: dto.gateLatencyMs,
        wokenZettelCount: dto.wokenZettelCount,
        wokenZettelIds: dto.wokenZettelIds,
        storedEntityIds: dto.storedEntityIds,
        estimatedTokensOffloaded: dto.estimatedTokensOffloaded,
        activeSkillIds: dto.activeSkillIds,
        outcomeStatus: dto.outcomeStatus,
        triggeredRecompile: dto.triggeredRecompile,
        autoCompileVersion: dto.autoCompileVersion,
      );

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

  Widget _buildTimeline(
    BuildContext context,
    ChatThreadPageDto? page,
    ChatShelfThreadDto? thread,
  ) {
    final ctrl = widget.controller;
    final entries = ctrl.visibleEntries;
    final streaming = ctrl.streamingBuffer;
    if (ctrl.loadingThread && page == null) return const ChatLoadingState();
    if (entries.isEmpty && streaming.isEmpty && !ctrl.isRunBusy) {
      final isInoThread = thread == null || thread.kind == ChatThreadKind.ino;
      return LayoutBuilder(
        builder: (context, constraints) => UiFadeThroughTransition(
          contentKey: 'empty:${thread?.threadId ?? 'ino'}',
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(24),
            child: ConstrainedBox(
              constraints: BoxConstraints(
                minHeight: (constraints.maxHeight - 48).clamp(
                  0,
                  double.infinity,
                ),
              ),
              child: Center(
                child: ConstrainedBox(
                  constraints: BoxConstraints(
                    maxWidth: isInoThread ? 620 : 440,
                  ),
                  child: isInoThread
                      ? ChatInoEmptyHero(
                          singleColumn: constraints.maxWidth < 460,
                          onPickPrompt: (prompt) {
                            _composerCtrl.text = prompt;
                            _composerCtrl.selection = TextSelection.collapsed(
                              offset: prompt.length,
                            );
                            _composerFocus.requestFocus();
                          },
                        )
                      : ChatPeerEmptyState(
                          title: thread.title,
                          avatarUrl: thread.avatarUrl,
                        ),
                ),
              ),
            ),
          ),
        ),
      );
    }

    final isRoom = thread?.kind == ChatThreadKind.room;
    return UiFadeThroughTransition(
      contentKey: 'timeline:${thread?.threadId ?? 'ino'}',
      child: Align(
        alignment: Alignment.topCenter,
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 760),
          child: ListView(
            controller: _scrollCtrl,
            padding: const EdgeInsets.fromLTRB(24, 20, 24, 20),
            children: [
              for (final entry in entries) ...[
                _buildEntry(context, entry, thread, isRoom: isRoom),
                const SizedBox(height: 20),
              ],
              if (streaming.isNotEmpty) ...[
                ChatThreadAssistantTile(
                  text: streaming,
                  streaming: true,
                  modelLabel: ctrl.activeModelLabel,
                ),
                const SizedBox(height: 20),
              ] else if (ctrl.isRunBusy) ...[
                const UiThinkingBubble(key: ValueKey('chat-ino-thinking')),
                const SizedBox(height: 20),
              ],
              if (ctrl.typingNames.isNotEmpty)
                UiTypingIndicator(names: ctrl.typingNames),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildEntry(
    BuildContext context,
    ChatEntryDto entry,
    ChatShelfThreadDto? thread, {
    required bool isRoom,
  }) {
    if (entry.kind == ChatEntryKind.callSummary && entry.callSummary != null) {
      return Align(
        alignment: Alignment.centerLeft,
        child: CallSummaryCard(
          summary: entry.callSummary!,
          onCallAgain:
              (thread != null &&
                  (widget.controller.activeThread?.canCall ?? thread.canCall))
              ? () => unawaited(
                  widget.callCoordinator.startCall(
                    context,
                    thread: thread,
                    video: entry.callSummary!.isVideo,
                  ),
                )
              : null,
        ),
      );
    }
    if (entry.kind == ChatEntryKind.system) {
      return UiSystemNoticePill(text: entry.text);
    }
    final attachments = [
      for (final a in entry.attachments)
        ChatEntryAttachmentItem(id: a.id, kind: a.kind, fileName: a.fileName),
    ];
    final reactions = [
      for (final r in entry.reactions)
        ChatReactionItem(emoji: r.emoji, count: r.accounts.length),
    ];
    final embeds = _buildEmbeds(entry.embeds);
    final onOpenSubThread = widget.onOpenSubThread == null
        ? null
        : () => widget.onOpenSubThread!(entry.id);
    if (entry.isSelf) {
      return ChatThreadSelfTile(
        entryId: entry.id,
        text: entry.text,
        attachments: attachments,
        embeds: embeds,
        threadReplyCount: entry.threadReplyCount,
        onOpenSubThread: onOpenSubThread,
        reactions: reactions,
      );
    }
    if (entry.isIno) {
      return Align(
        alignment: Alignment.centerLeft,
        child: ChatThreadAssistantTile(
          key: ValueKey('msg-ino:${entry.id}'),
          entryId: entry.id,
          text: entry.text,
          modelLabel: entry.modelLabel ?? entry.modelId,
          roomOnly: isRoom && entry.roomOnly,
          toolNames: entry.toolNames,
          reactions: reactions,
          embeds: embeds,
          threadReplyCount: entry.threadReplyCount,
          onOpenSubThread: onOpenSubThread,
          errorText: entry.errorText,
          giReceipt: entry.giReceipt == null
              ? null
              : _toUiGiReceipt(entry.giReceipt!),
          copied: _copiedEntryId == entry.id,
          onCopy: () => unawaited(_copyEntry(entry)),
          onRetry: () =>
              unawaited(widget.controller.regenerateReply(entryId: entry.id)),
        ),
      );
    }
    return ChatThreadPeerTile(
      entryId: entry.id,
      senderName: entry.senderName,
      senderAvatarUrl: entry.senderAvatarUrl,
      text: entry.text,
      attachments: attachments,
      embeds: embeds,
      threadReplyCount: entry.threadReplyCount,
      onOpenSubThread: onOpenSubThread,
      reactions: reactions,
    );
  }

  Widget _buildComposerDock(
    BuildContext context,
    ChatThreadPageDto? page,
    ChatShelfThreadDto? thread,
    bool canCall,
  ) {
    final ctrl = widget.controller;
    final busy = ctrl.isRunBusy;
    final showModelPicker = thread == null || thread.kind != ChatThreadKind.dm;
    final placeholder = thread == null || thread.kind == ChatThreadKind.ino
        ? 'Ask anything…'
        : 'Message ${thread.title}…';
    final slashItems = matchChatSlashCommands(
      text: _composerCtrl.text,
      dismissedDraft: _slashDismissedDraft,
      canCall: canCall,
    );
    final hasBlockedPrompt =
        widget.dockedPrompt != null || (page?.blocked == true);

    if (hasBlockedPrompt && !_chattingAboutPrompt) {
      return UiComposerDockSurface(
        contentKey: 'docked-prompt',
        child:
            widget.dockedPrompt ??
            DockedPromptComposer(
              title: 'Ino is waiting for your input',
              subtitle: 'Choose an action below, or press Esc to ask Ino a question first.',
              options: const [
                DockedPromptOption(
                  id: 'continue',
                  label: 'Refresh and continue',
                  isPrimary: true,
                ),
                DockedPromptOption(id: 'chat', label: 'Chat about this'),
              ],
              onSelect: (opt) {
                if (opt.id == 'chat') {
                  setState(() => _chattingAboutPrompt = true);
                  _composerFocus.requestFocus();
                } else {
                  unawaited(ctrl.refreshActiveThread(silent: false));
                }
              },
              onDeferToChat: () {
                setState(() => _chattingAboutPrompt = true);
                _composerFocus.requestFocus();
              },
            ),
      );
    }

    final submitButton = widget.session != null
        ? ListenableBuilder(
            listenable: widget.session!.preferences,
            builder: (context, _) => UiComposerSubmitButton(
              key: const ValueKey('chat-composer-send-btn'),
              busy: busy,
              enabled: _canSend,
              submitLabel:
                  widget.session!.preferences.value.composerSubmitLabel,
              onSend: _submit,
              onStop: () => unawaited(ctrl.stopRun()),
            ),
          )
        : UiComposerSubmitButton(
            key: const ValueKey('chat-composer-send-btn'),
            busy: busy,
            enabled: _canSend,
            submitLabel: null,
            onSend: _submit,
            onStop: () => unawaited(ctrl.stopRun()),
          );

    return UiComposerDockSurface(
      contentKey: 'composer-dock',
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (hasBlockedPrompt && _chattingAboutPrompt) ...[
            PromptWaitingBanner(
              title: 'Needs your response',
              onResume: () => setState(() => _chattingAboutPrompt = false),
            ),
            const SizedBox(height: 8),
          ],
          if (slashItems.isNotEmpty) ...[
            ChatSlashCommandMenu(
              items: slashItems,
              selectedIndex: _slashSelectedIndex.clamp(
                0,
                slashItems.length - 1,
              ),
              onSelect: (item) => _executeSlashCommand(item, thread),
            ),
            const SizedBox(height: 8),
          ] else if (SlashCommandComposerOverlay.resolveSuggestions(
            _composerCtrl.text,
            members: widget.spaceMembers,
          ).isNotEmpty)
            SlashCommandComposerOverlay(
              draftText: _composerCtrl.text,
              members: widget.spaceMembers,
              selectedIndex: _slashSelectedIndex,
              onSelect: (item) {
                final next = SlashCommandComposerOverlay.applySelection(
                  _composerCtrl.text,
                  item,
                );
                _composerCtrl.value = TextEditingValue(
                  text: next,
                  selection: TextSelection.collapsed(offset: next.length),
                );
              },
            ),
          ChatThreadComposerBar(
            focused: _composerFocused,
            controller: _composerCtrl,
            focusNode: _composerFocus,
            placeholder: placeholder,
            canAttach: _uploader != null && !_uploadingAttachment,
            uploadingAttachment: _uploadingAttachment,
            onPickAttachment: () => unawaited(_pickAndUploadAttachment()),
            onChanged: ctrl.notifyComposerChanged,
            workProgressBar: _workActive
                ? ChatWorkProgressBar(
                    progress: _workProgress,
                    title: _workTitle,
                    done: _workDone,
                    total: _workTotal,
                    cancelling: _cancellingWork,
                    canCancel: _workId != null && _workId!.isNotEmpty,
                    onCancel: () => unawaited(_cancelActiveWork()),
                  )
                : null,
            stagedAttachments: [
              for (final att in _stagedAttachments)
                ChatStagedAttachmentItem(
                  id: att.id,
                  kind: att.kind,
                  label: att.fileName,
                  chipKey: ValueKey('chat-attachment-chip:${att.id}'),
                  onRemove: () => setState(
                    () => _stagedAttachments.removeWhere((a) => a.id == att.id),
                  ),
                ),
            ],
            onKeyEvent: (_, event) {
              if (event is! KeyDownEvent && event is! KeyRepeatEvent) {
                return KeyEventResult.ignored;
              }
              final key = event.logicalKey;
              if (slashItems.isNotEmpty) {
                if (key == LogicalKeyboardKey.escape) {
                  setState(() => _slashDismissedDraft = _composerCtrl.text);
                  return KeyEventResult.handled;
                }
                if (key == LogicalKeyboardKey.arrowDown) {
                  setState(
                    () => _slashSelectedIndex =
                        (_slashSelectedIndex + 1) % slashItems.length,
                  );
                  return KeyEventResult.handled;
                }
                if (key == LogicalKeyboardKey.arrowUp) {
                  setState(
                    () => _slashSelectedIndex =
                        (_slashSelectedIndex - 1 + slashItems.length) %
                        slashItems.length,
                  );
                  return KeyEventResult.handled;
                }
                if (key == LogicalKeyboardKey.enter ||
                    key == LogicalKeyboardKey.numpadEnter) {
                  if (event is KeyDownEvent) {
                    _executeSlashCommand(
                      slashItems[_slashSelectedIndex.clamp(
                        0,
                        slashItems.length - 1,
                      )],
                      thread,
                    );
                  }
                  return KeyEventResult.handled;
                }
              }
              if (key == LogicalKeyboardKey.arrowUp &&
                  hasBlockedPrompt &&
                  _chattingAboutPrompt &&
                  _composerCtrl.text.isEmpty) {
                setState(() => _chattingAboutPrompt = false);
                return KeyEventResult.handled;
              }
              if (event is KeyDownEvent &&
                  (key == LogicalKeyboardKey.enter ||
                      key == LogicalKeyboardKey.numpadEnter) &&
                  !HardwareKeyboard.instance.isShiftPressed) {
                _submit();
                return KeyEventResult.handled;
              }
              return KeyEventResult.ignored;
            },
            modelPillBuilder: showModelPicker
                ? (maxW) => ModelPickerButton(
                    key: const ValueKey('chat-composer-model-pill'),
                    models: ctrl.availableModels,
                    activeModelId: ctrl.activeModelId,
                    activeModelLabel: ctrl.activeModelLabel,
                    activeProviderIcon: ctrl.activeProviderIcon,
                    hasWarning: ctrl.activeModelHasWarning,
                    maxTriggerWidth: maxW,
                    onSelect: (id) =>
                        unawaited(ctrl.selectModel(id, makeDefault: true)),
                    onPin: (id) =>
                        unawaited(ctrl.selectModel(id, makeDefault: true)),
                    onDownloadLocalModel: widget.session != null
                        ? (id) async {
                            await widget.session!.callNeuron(
                              'ai.models',
                              'main',
                              'DownloadLocalModel',
                              [id],
                            );
                            await ctrl.refreshShelf(silent: true);
                          }
                        : null,
                    onSaveProviderKey: widget.session != null
                        ? (pid, key) async {
                            await widget.session!.callNeuron(
                              'ai.models',
                              'main',
                              'SaveProviderCredential',
                              [pid, key],
                            );
                            await ctrl.refreshShelf(silent: true);
                          }
                        : null,
                    onOpenApiKeys: widget.session != null
                        ? () => widget.session!.activate(
                            WorkspaceAppActivation.settings(
                              brainId: widget.session!.brainId,
                              tab: 'keys',
                              section: 'keys',
                            ),
                          )
                        : null,
                  )
                : null,
            voiceButton: UiVoiceInput(
              key: const ValueKey('chat-composer-voice-btn'),
              enabled: !busy && !_uploadingAttachment,
              label: 'Dictate message',
              onTranscribe: _transcriber,
              onDraft: _appendTranscribedDraft,
            ),
            submitButton: submitButton,
          ),
        ],
      ),
    );
  }
}
