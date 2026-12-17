import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../src/chat/model_picker.dart';
import '../../src/chat/picked_file_bytes.dart';
import '../../src/composition/brain_session_controller.dart';
import '../../src/composition/shell_activation.dart';
import '../../src/core/friendly_error_banner.dart';
import '../../src/design/patterns/controls.dart';
import '../../src/design/patterns/conversation_patterns.dart';
import '../../src/design/patterns/prompt_dock_surface.dart';
import '../../src/design/patterns/session_patterns.dart';
import '../../src/design/patterns/ui_avatar.dart';
import '../../src/design/stage/prompt_dock.dart';
import '../../src/nodes/node_context.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import '../../src/wire/wire.dart';
import '../../src/widgets/voice/ui_voice_input.dart';
import 'call_summary_card.dart';
import 'chat_call_coordinator.dart';
import 'chat_workspace_client.dart';
import 'chat_workspace_controller.dart';
import 'skill_bundle_card.dart';
import 'slash_command_composer.dart';
import 'spaces_client.dart';

/// Native Warm Ink & Paper Chat thread surface (`DESIGN.md §13.3` & `§14`).
///
/// Features:
/// - 52px header with real thread title, Lucide status icon + word, `CanCall`-gated
///   Voice/Video buttons, Pin, and More menu (Rename / History / Leave).
/// - Strictly bounded `FriendlyErrorBanner` (`maxHeight: 96`, Retry/Details/Dismiss).
/// - 760px message stream: tokenized `bubbleMine`/`onBubbleMine` user bubbles,
///   unbubbled Ino replies (`680px` max) with model footer + Copy/Retry,
///   structured [CallSummaryCard] entries, live streaming buffer, and typing bar.
/// - Floating composer (`surfaceCard`, radius `20`, focus accent + ring) with
///   Attach (`paperclip`), always-visible **Model Pill** beside Send, **single**
///   unified Voice button (no twin mics), and Send/Stop action.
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
    if (oldWidget.session != widget.session) {
      _subscribeWorkProgress();
    }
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

  bool _matchesActiveThread(String convKey, String? activeId) {
    if (activeId == null || convKey.isEmpty) return false;
    return convKey == activeId || convKey == 'conversations/$activeId';
  }

  void _applyWorkSnapshot(Map<String, dynamic> event) {
    final phase = event['phase'] as String? ?? '';
    final workId = event['workId'] as String?;
    final done = (event['done'] as num?)?.toInt() ?? 0;
    final total = (event['total'] as num?)?.toInt() ?? 0;
    final title = event['title'] as String?;
    final blockedPrompt = event['blockedPrompt'] as String?;
    if (phase == 'running') {
      _workActive = true;
      _workId = workId;
      _workDone = done;
      _workTotal = total;
      _workProgress = (total > 0 && done > 0)
          ? (done / total).clamp(0.0, 1.0)
          : null;
      _workTitle = title;
    } else if (phase == 'blocked') {
      _workActive = true;
      _workId = workId;
      _workDone = done;
      _workTotal = total;
      _workProgress = total > 0 ? (done / total).clamp(0.0, 1.0) : 0.0;
      _workTitle = blockedPrompt != null && blockedPrompt.isNotEmpty
          ? 'Blocked: $blockedPrompt'
          : (title != null ? 'Blocked: $title' : 'Blocked');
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
      if (mounted) {
        setState(_resetWorkProgress);
      }
    } catch (_) {
      if (mounted) {
        setState(() => _cancellingWork = false);
      }
    }
  }

  Future<void> _hydrateActiveWork() async {
    final session = widget.session;
    final expectedThreadId = widget.controller.activeThreadId;
    if (session == null || expectedThreadId == null) {
      if (mounted && _workActive) {
        setState(_resetWorkProgress);
      }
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
          final convKey = map['conversationKey'] as String? ?? '';
          final phase = map['phase'] as String? ?? '';
          if (_matchesActiveThread(convKey, expectedThreadId) &&
              (phase == 'running' || phase == 'blocked')) {
            setState(() => _applyWorkSnapshot(map));
            return;
          }
        }
      }
      if (_workActive) {
        setState(_resetWorkProgress);
      }
    } catch (_) {
      // Live watchSignal continues delivering progress even if initial list probe fails.
    }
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
    final nextThreadId = ctrl.activeThreadId;
    final nextEntries = ctrl.visibleEntries.length;
    final nextStreaming = ctrl.streamingBuffer.length;
    final nextBusy = ctrl.isRunBusy;

    final threadSwitched = nextThreadId != _lastThreadId;
    final entriesGrew = nextEntries > _lastEntryCount;
    final busyStarted = nextBusy && !_lastRunBusy;
    final streamingGrew = nextStreaming > _lastStreamingLength;

    _lastThreadId = nextThreadId;
    _lastEntryCount = nextEntries;
    _lastStreamingLength = nextStreaming;
    _lastRunBusy = nextBusy;

    if (threadSwitched) {
      _chattingAboutPrompt = false;
      _slashSelectedIndex = 0;
      _slashDismissedDraft = null;
      unawaited(_hydrateActiveWork());
      if (nextEntries > 0) {
        _scrollToBottom(animated: false, force: true);
      }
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
      final nearBottom = (pos.maxScrollExtent - pos.pixels) <= 160;
      if (!force && !nearBottom) return;
      final target = pos.maxScrollExtent;
      if (animated) {
        unawaited(
          _scrollCtrl.animateTo(
            target,
            duration: const Duration(milliseconds: 180),
            curve: Curves.easeOutCubic,
          ),
        );
      } else {
        _scrollCtrl.jumpTo(target);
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

  List<_SlashCommandItem> _matchingSlashCommands(
    ChatShelfThreadDto? thread,
    ChatThreadPageDto? page,
  ) {
    final text = _composerCtrl.text;
    if (!text.startsWith('/') || text.contains('\n') || text.length > 24) {
      return const [];
    }
    if (_slashDismissedDraft == text) return const [];
    final q = text.substring(1).trim().toLowerCase();
    final canCall =
        (page?.canCall ?? thread?.canCall ?? false) && thread != null;
    final all = <_SlashCommandItem>[
      const _SlashCommandItem(
        command: '/new',
        description: 'Start a fresh Ino chat',
      ),
      const _SlashCommandItem(
        command: '/history',
        description: 'Browse archived chats',
      ),
      const _SlashCommandItem(
        command: '/friends',
        description: 'Open People & Friends',
      ),
      if (canCall) ...[
        const _SlashCommandItem(
          command: '/call',
          description: 'Start a voice call',
        ),
        const _SlashCommandItem(
          command: '/video',
          description: 'Start a video call',
        ),
      ],
      const _SlashCommandItem(
        command: '/clear',
        description: 'Clear Today sessions',
      ),
    ];
    if (q.isEmpty) return all;
    return [
      for (final item in all)
        if (item.command.toLowerCase().contains(q) ||
            item.description.toLowerCase().contains(q))
          item,
    ];
  }

  void _executeSlashCommand(
    _SlashCommandItem item,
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
      case '/call':
        if (thread != null) {
          unawaited(
            widget.callCoordinator.startCall(
              context,
              thread: thread,
              video: false,
            ),
          );
        }
      case '/video':
        if (thread != null) {
          unawaited(
            widget.callCoordinator.startCall(
              context,
              thread: thread,
              video: true,
            ),
          );
        }
      case '/clear':
        unawaited(widget.controller.clearTodaySessions());
    }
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
      if (mounted) {
        widget.controller.setError(e, action: 'attach this file');
      }
    } finally {
      if (mounted) setState(() => _uploadingAttachment = false);
    }
  }

  void _appendTranscribedDraft(String transcript) {
    final trimmed = transcript.trim();
    if (trimmed.isEmpty) return;
    final current = _composerCtrl.text;
    final next = current.isEmpty
        ? trimmed
        : (current.endsWith(' ') || current.endsWith('\n')
              ? '$current$trimmed'
              : '$current $trimmed');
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

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final ctrl = widget.controller;
    final page = ctrl.activeThread;
    final thread = page?.thread;
    final activeError = widget.callCoordinator.callError ?? ctrl.error;
    final isCallError = widget.callCoordinator.callError != null;

    return ColoredBox(
      key: const ValueKey('chat-thread-view'),
      color: c.surfacePage,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildHeader(context, c, page, thread),
          if (thread != null &&
              thread.inCall &&
              widget.callCoordinator.activeCallThreadId != thread.threadId)
            _buildIncomingCallBanner(context, c, thread),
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
          Expanded(child: _buildTimeline(context, c, page, thread)),
          _buildComposerDock(context, c, page, thread),
        ],
      ),
    );
  }

  Widget _buildIncomingCallBanner(
    BuildContext context,
    UiColors c,
    ChatShelfThreadDto thread,
  ) {
    return Container(
      key: const ValueKey('chat-thread-active-call-banner'),
      margin: const EdgeInsets.fromLTRB(16, 10, 16, 0),
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(color: c.done.withValues(alpha: 0.45)),
      ),
      child: Row(
        children: [
          Icon(LucideIcons.phoneCall, size: 16, color: c.done),
          const SizedBox(width: 10),
          Expanded(
            child: Text(
              '${thread.title} is in a live call — join now',
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                13,
                weight: FontWeight.w600,
                color: c.textStrong,
              ),
            ),
          ),
          const SizedBox(width: 8),
          UiMixButton.preset(
            key: const ValueKey('chat-thread-join-voice-btn'),
            label: 'Join Voice',
            iconData: LucideIcons.phone,
            style: UiMixButtonStyle.primary,
            compact: true,
            onPressed: widget.callCoordinator.starting
                ? null
                : () => unawaited(
                    widget.callCoordinator.startCall(
                      context,
                      thread: thread,
                      video: false,
                    ),
                  ),
          ),
          const SizedBox(width: 6),
          UiMixButton.preset(
            key: const ValueKey('chat-thread-join-video-btn'),
            label: 'Video',
            iconData: LucideIcons.video,
            style: UiMixButtonStyle.secondary,
            compact: true,
            onPressed: widget.callCoordinator.starting
                ? null
                : () => unawaited(
                    widget.callCoordinator.startCall(
                      context,
                      thread: thread,
                      video: true,
                    ),
                  ),
          ),
        ],
      ),
    );
  }

  Widget _buildHeader(
    BuildContext context,
    UiColors c,
    ChatThreadPageDto? page,
    ChatShelfThreadDto? thread,
  ) {
    final title = thread?.title ?? 'Ino';
    final (statusIcon, statusColor, statusLabel) = _headerStatus(
      c,
      page,
      thread,
    );
    final canCall = page?.canCall ?? thread?.canCall ?? false;

    return LayoutBuilder(
      builder: (context, constraints) {
        final maxW = constraints.hasBoundedWidth ? constraints.maxWidth : 800.0;
        final isCompact = maxW < 460;
        final isUltraCompact = maxW < 360;
        final btnSize = isUltraCompact ? 26.0 : 30.0;
        final btnIconSize = isUltraCompact ? 14.0 : 15.0;
        final gap = isUltraCompact ? 2.0 : 4.0;
        final foldPin = isUltraCompact && thread != null;
        final showMoreMenu =
            thread != null &&
            ((page?.canRename ?? false) ||
                (page?.canArchive ?? false) ||
                (page?.canLeave ?? false) ||
                foldPin);

        return Container(
          key: const ValueKey('chat-thread-header'),
          height: 52,
          padding: EdgeInsets.symmetric(horizontal: isUltraCompact ? 10 : 14),
          decoration: BoxDecoration(
            color: c.surfacePage,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            children: [
              if (widget.showSidebarToggle) ...[
                UiMixIconButton(
                  key: const ValueKey('chat-header-show-sidebar'),
                  icon: LucideIcons.panelLeftOpen,
                  tooltip: 'Show sidebar',
                  size: btnSize,
                  iconSize: isUltraCompact ? 14 : 16,
                  onPressed: widget.onToggleSidebar,
                ),
                SizedBox(width: isUltraCompact ? 4 : 8),
              ],
              if (thread == null || thread.kind == ChatThreadKind.ino)
                UiInoTile(size: isUltraCompact ? 26 : 30)
              else
                UiAvatar(
                  name: title,
                  imageUrl: thread.avatarUrl,
                  size: isUltraCompact ? 26 : 30,
                  statusIcon: thread.online ? LucideIcons.lock : null,
                  statusColor: c.done,
                ),
              SizedBox(width: isUltraCompact ? 8 : 10),
              Expanded(
                child: Column(
                  mainAxisAlignment: MainAxisAlignment.center,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      title,
                      key: const ValueKey('chat-header-title'),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        15,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                    Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(statusIcon, size: 11.5, color: statusColor),
                        const SizedBox(width: 4),
                        Flexible(
                          child: Text(
                            statusLabel,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              if (page?.blocked == true || widget.dockedPrompt != null) ...[
                SizedBox(width: isUltraCompact ? 4 : 8),
                Tooltip(
                  message: 'Needs your response',
                  child: Container(
                    key: const ValueKey('chat-header-needs-response'),
                    padding: EdgeInsets.symmetric(
                      horizontal: isUltraCompact ? 6 : 8,
                      vertical: 3,
                    ),
                    decoration: BoxDecoration(
                      color: c.accentTint,
                      borderRadius: BorderRadius.circular(UiRadius.pill),
                      border: Border.all(
                        color: c.accent.withValues(alpha: 0.35),
                      ),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(LucideIcons.hand, size: 12, color: c.accent),
                        if (!isUltraCompact) ...[
                          const SizedBox(width: 5),
                          Text(
                            isCompact ? 'Respond' : 'Needs your response',
                            style: UiType.textStyle(
                              12,
                              weight: FontWeight.w600,
                              color: c.accent,
                            ),
                          ),
                        ],
                      ],
                    ),
                  ),
                ),
              ],
              if (canCall && thread != null) ...[
                SizedBox(width: gap),
                UiMixIconButton(
                  key: const ValueKey('chat-header-voice-call-btn'),
                  icon: LucideIcons.phone,
                  tooltip: 'Voice call',
                  size: btnSize,
                  iconSize: btnIconSize,
                  onPressed: widget.callCoordinator.starting
                      ? null
                      : () => unawaited(
                          widget.callCoordinator.startCall(
                            context,
                            thread: thread,
                            video: false,
                          ),
                        ),
                ),
                SizedBox(width: gap),
                UiMixIconButton(
                  key: const ValueKey('chat-header-video-call-btn'),
                  icon: LucideIcons.video,
                  tooltip: 'Video call',
                  size: btnSize,
                  iconSize: btnIconSize,
                  onPressed: widget.callCoordinator.starting
                      ? null
                      : () => unawaited(
                          widget.callCoordinator.startCall(
                            context,
                            thread: thread,
                            video: true,
                          ),
                        ),
                ),
              ],
              if (thread != null && !foldPin) ...[
                SizedBox(width: gap),
                UiMixIconButton(
                  key: const ValueKey('chat-header-pin-btn'),
                  icon: thread.pinned ? LucideIcons.pinOff : LucideIcons.pin,
                  tooltip: thread.pinned ? 'Unpin' : 'Pin',
                  size: btnSize,
                  iconSize: btnIconSize,
                  onPressed: () =>
                      unawaited(widget.controller.togglePin(thread)),
                ),
              ],
              if (showMoreMenu) ...[
                SizedBox(width: gap),
                PopupMenuButton<String>(
                  key: const ValueKey('chat-header-more-btn'),
                  tooltip: 'More options',
                  padding: EdgeInsets.zero,
                  color: c.surfaceCard,
                  surfaceTintColor: UiColors.transparent,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(UiRadius.input),
                    side: BorderSide(color: c.borderHairline),
                  ),
                  onSelected: (value) {
                    switch (value) {
                      case 'pin':
                        unawaited(widget.controller.togglePin(thread));
                      case 'members':
                        unawaited(_openMembersSheet(thread, page));
                      case 'rename':
                        widget.onRenameThread(thread);
                      case 'archive':
                        unawaited(
                          widget.controller.archiveThread(thread.threadId),
                        );
                      case 'leave':
                        unawaited(
                          widget.controller.leaveThread(thread.threadId),
                        );
                    }
                  },
                  itemBuilder: (_) => [
                    if (foldPin)
                      PopupMenuItem(
                        value: 'pin',
                        child: _HeaderMenuRow(
                          icon: thread.pinned
                              ? LucideIcons.pinOff
                              : LucideIcons.pin,
                          label: thread.pinned ? 'Unpin' : 'Pin',
                        ),
                      ),
                    if (thread.kind == ChatThreadKind.room && thread.isHost)
                      const PopupMenuItem(
                        value: 'members',
                        child: _HeaderMenuRow(
                          icon: LucideIcons.users,
                          label: 'Members',
                        ),
                      ),
                    if (page?.canRename ?? false)
                      const PopupMenuItem(
                        value: 'rename',
                        child: _HeaderMenuRow(
                          icon: LucideIcons.pencil,
                          label: 'Rename chat',
                        ),
                      ),
                    if (page?.canArchive ?? false)
                      const PopupMenuItem(
                        value: 'archive',
                        child: _HeaderMenuRow(
                          icon: LucideIcons.archive,
                          label: 'Move to History',
                        ),
                      ),
                    if (page?.canLeave ?? false)
                      const PopupMenuItem(
                        value: 'leave',
                        child: _HeaderMenuRow(
                          icon: LucideIcons.logOut,
                          label: 'Leave room',
                          danger: true,
                        ),
                      ),
                  ],
                  child: SizedBox(
                    width: btnSize,
                    height: btnSize,
                    child: Center(
                      child: Icon(
                        LucideIcons.ellipsis,
                        size: isUltraCompact ? 14 : 16,
                        color: c.textMuted,
                      ),
                    ),
                  ),
                ),
              ],
            ],
          ),
        );
      },
    );
  }

  Future<void> _openMembersSheet(
    ChatShelfThreadDto thread,
    ChatThreadPageDto? page,
  ) async {
    await showDialog<void>(
      context: context,
      builder: (_) => _MembersSheet(
        thread: thread,
        page: page,
        controller: widget.controller,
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

  Widget _buildTimeline(
    BuildContext context,
    UiColors c,
    ChatThreadPageDto? page,
    ChatShelfThreadDto? thread,
  ) {
    final ctrl = widget.controller;
    final entries = ctrl.visibleEntries;
    final streaming = ctrl.streamingBuffer;
    final typing = ctrl.typingNames;

    if (ctrl.loadingThread && page == null) {
      return Center(
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            WorkingSpinner(size: 14, color: c.accent),
            const SizedBox(width: 8),
            Text(
              'Loading conversation…',
              style: UiType.textStyle(13.5, color: c.textMuted),
            ),
          ],
        ),
      );
    }

    if (entries.isEmpty && streaming.isEmpty && !ctrl.isRunBusy) {
      final isInoThread = thread == null || thread.kind == ChatThreadKind.ino;
      return LayoutBuilder(
        builder: (context, constraints) {
          final singleColumn = constraints.maxWidth < 460;
          return UiFadeThroughTransition(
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
                        ? _InoEmptyHero(
                            singleColumn: singleColumn,
                            onPickPrompt: (prompt) {
                              _composerCtrl.text = prompt;
                              _composerCtrl.selection = TextSelection.collapsed(
                                offset: prompt.length,
                              );
                              _composerFocus.requestFocus();
                            },
                          )
                        : Column(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              UiAvatar(
                                name: thread.title,
                                imageUrl: thread.avatarUrl,
                                size: 48,
                              ),
                              const SizedBox(height: 14),
                              Text(
                                thread.title,
                                textAlign: TextAlign.center,
                                style: UiType.displayStyle(
                                  20,
                                  weight: FontWeight.w700,
                                  color: c.textStrong,
                                ),
                              ),
                              const SizedBox(height: 6),
                              Text(
                                'Messages in this conversation are end-to-end encrypted.',
                                textAlign: TextAlign.center,
                                style: UiType.textStyle(
                                  13.5,
                                  color: c.textMuted,
                                  height: 1.45,
                                ),
                              ),
                            ],
                          ),
                  ),
                ),
              ),
            ),
          );
        },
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
                _buildEntry(context, c, entry, thread, isRoom: isRoom),
                const SizedBox(height: 20),
              ],
              if (streaming.isNotEmpty) ...[
                _buildAssistantReply(
                  c,
                  text: streaming,
                  streaming: true,
                  modelLabel: ctrl.activeModelLabel,
                ),
                const SizedBox(height: 20),
              ] else if (ctrl.isRunBusy) ...[
                Align(
                  alignment: Alignment.centerLeft,
                  child: Container(
                    key: const ValueKey('chat-ino-thinking'),
                    padding: const EdgeInsets.symmetric(
                      horizontal: 14,
                      vertical: 10,
                    ),
                    decoration: BoxDecoration(
                      color: c.surfaceCard,
                      borderRadius: const BorderRadius.only(
                        topLeft: Radius.circular(UiRadius.bubble),
                        topRight: Radius.circular(UiRadius.bubble),
                        bottomRight: Radius.circular(UiRadius.bubble),
                        bottomLeft: Radius.circular(6),
                      ),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        UiLottie(
                          asset: 'assets/lottie/ino_thinking.json',
                          width: 22,
                          height: 22,
                          fallbackIcon: 'sparkles',
                          fallbackColor: c.accent,
                        ),
                        const SizedBox(width: 8),
                        Text(
                          'Ino is thinking…',
                          style: UiType.textStyle(
                            13.5,
                            weight: FontWeight.w500,
                            color: c.textMuted,
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 20),
              ],
              if (typing.isNotEmpty)
                Padding(
                  padding: const EdgeInsets.only(top: 4),
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      WorkingSpinner(size: 12, color: c.textMuted),
                      const SizedBox(width: 6),
                      Text(
                        '${typing.join(', ')} typing…',
                        style: UiType.textStyle(12.5, color: c.textMuted),
                      ),
                    ],
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildEntry(
    BuildContext context,
    UiColors c,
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
      return Center(
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
          decoration: BoxDecoration(
            color: c.surfaceSunk,
            borderRadius: BorderRadius.circular(UiRadius.pill),
            border: Border.all(color: c.borderHairline),
          ),
          child: Text(
            entry.text,
            style: UiType.textStyle(12, color: c.textMuted),
          ),
        ),
      );
    }

    if (entry.isSelf) {
      return Align(
        alignment: Alignment.centerRight,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.end,
          mainAxisSize: MainAxisSize.min,
          children: [
            if (entry.attachments.isNotEmpty) ...[
              Wrap(
                spacing: 6,
                runSpacing: 6,
                alignment: WrapAlignment.end,
                children: [
                  for (final att in entry.attachments)
                    _AttachmentBadgeChip(attachment: att),
                ],
              ),
              if (entry.text.isNotEmpty) const SizedBox(height: 6),
            ],
            if (entry.text.isNotEmpty)
              UiUserBubble(
                key: ValueKey('msg-self:${entry.id}'),
                child: SelectableText(entry.text),
              ),
            for (final embed in entry.embeds)
              SkillBundleCard(
                embed: embed,
                installed:
                    widget.isSkillEmbedInstalled?.call(
                      embed.targetId ?? embed.title,
                    ) ??
                    false,
                onInstall: widget.onInstallSkillEmbed,
              ),
            if (entry.threadReplyCount > 0 && widget.onOpenSubThread != null)
              _buildSubThreadPill(c, entry.id, entry.threadReplyCount),
            if (entry.reactions.isNotEmpty) ...[
              const SizedBox(height: 4),
              _buildReactionRow(c, entry.reactions),
            ],
          ],
        ),
      );
    }

    if (entry.isIno) {
      return Align(
        alignment: Alignment.centerLeft,
        child: _buildAssistantReply(
          c,
          key: ValueKey('msg-ino:${entry.id}'),
          entryId: entry.id,
          text: entry.text,
          modelLabel: entry.modelLabel ?? entry.modelId,
          roomOnly: isRoom && entry.roomOnly,
          toolNames: entry.toolNames,
          reactions: entry.reactions,
          embeds: entry.embeds,
          threadReplyCount: entry.threadReplyCount,
          errorText: entry.errorText,
          giReceipt: entry.giReceipt,
          copied: _copiedEntryId == entry.id,
          onCopy: () => unawaited(_copyEntry(entry)),
          onRetry: () =>
              unawaited(widget.controller.regenerateReply(entryId: entry.id)),
        ),
      );
    }

    // Other human participant message in DM / Room.
    return Align(
      alignment: Alignment.centerLeft,
      child: UiPeerMessageBubble(
        senderName: entry.senderName,
        senderAvatarUrl: entry.senderAvatarUrl,
        bubbleKey: ValueKey('msg-peer:${entry.id}'),
        body: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            if (entry.attachments.isNotEmpty) ...[
              Wrap(
                spacing: 6,
                runSpacing: 6,
                children: [
                  for (final att in entry.attachments)
                    _AttachmentBadgeChip(attachment: att),
                ],
              ),
              if (entry.text.isNotEmpty) const SizedBox(height: 6),
            ],
            if (entry.text.isNotEmpty)
              SelectableText(
                entry.text,
                style: UiType.textStyle(14, color: c.textStrong, height: 1.45),
              ),
            for (final embed in entry.embeds)
              SkillBundleCard(
                embed: embed,
                installed:
                    widget.isSkillEmbedInstalled?.call(
                      embed.targetId ?? embed.title,
                    ) ??
                    false,
                onInstall: widget.onInstallSkillEmbed,
              ),
            if (entry.threadReplyCount > 0 && widget.onOpenSubThread != null)
              _buildSubThreadPill(c, entry.id, entry.threadReplyCount),
            if (entry.reactions.isNotEmpty) ...[
              const SizedBox(height: 4),
              _buildReactionRow(c, entry.reactions),
            ],
          ],
        ),
      ),
    );
  }

  Widget _buildReactionRow(UiColors c, List<ChatReactionDto> reactions) => Wrap(
    spacing: 4,
    runSpacing: 4,
    children: [
      for (final reaction in reactions)
        Container(
          key: ValueKey('chat-reaction:${reaction.emoji}'),
          padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(UiRadius.pill),
            border: Border.all(color: c.borderHairline),
          ),
          child: Text(
            '${reaction.emoji} ${reaction.accounts.length}',
            style: UiType.textStyle(11.5, color: c.textBody),
          ),
        ),
    ],
  );

  Widget _buildSubThreadPill(UiColors c, String entryId, int replyCount) =>
      Padding(
        padding: const EdgeInsets.only(top: 4),
        child: InkWell(
          key: ValueKey('open-sub-thread:$entryId'),
          onTap: () => widget.onOpenSubThread?.call(entryId),
          borderRadius: BorderRadius.circular(UiRadius.pill),
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
            decoration: BoxDecoration(
              color: c.accentTint,
              borderRadius: BorderRadius.circular(UiRadius.pill),
              border: Border.all(color: c.accentBorder),
            ),
            child: Text(
              '$replyCount ${replyCount == 1 ? 'reply' : 'replies'}',
              style: UiType.tabularStyle(
                11.5,
                weight: FontWeight.w600,
                color: c.accent,
              ),
            ),
          ),
        ),
      );

  Widget _buildAssistantReply(
    UiColors c, {
    Key? key,
    String? entryId,
    required String text,
    String? modelLabel,
    bool roomOnly = false,
    bool streaming = false,
    List<String> toolNames = const [],
    List<ChatReactionDto> reactions = const [],
    List<RichEmbedDto> embeds = const [],
    int threadReplyCount = 0,
    String? errorText,
    GiTurnReceiptDto? giReceipt,
    bool copied = false,
    VoidCallback? onCopy,
    VoidCallback? onRetry,
  }) {
    final trimmedError = errorText?.trim();
    return UiAssistantMessage(
      key: key,
      keepActionsVisible: copied,
      model: modelLabel,
      modelIcon: streaming ? WorkingSpinner(size: 11, color: c.accent) : null,
      giReceipt: giReceipt == null ? null : _toUiGiReceipt(giReceipt),
      actions: [
        if (!streaming && onCopy != null)
          UiMessageAction(
            icon: copied ? LucideIcons.check : LucideIcons.copy,
            hint: copied ? 'Copied' : 'Copy reply',
            onTap: onCopy,
          ),
        if (!streaming && onRetry != null)
          UiMessageAction(
            icon: LucideIcons.rotateCcw,
            hint: 'Regenerate reply',
            onTap: onRetry,
          ),
      ],
      above: [
        if (roomOnly)
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Text(
                '@Ino',
                style: UiType.textStyle(
                  12,
                  weight: FontWeight.w600,
                  color: c.textStrong,
                ),
              ),
              const SizedBox(width: 6),
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 1),
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  borderRadius: BorderRadius.circular(UiRadius.xs),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Text(
                  'Room only',
                  style: UiType.textStyle(11.5, color: c.textMuted),
                ),
              ),
            ],
          ),
        if (toolNames.isNotEmpty)
          Wrap(
            spacing: 6,
            runSpacing: 4,
            children: [
              for (final (idx, tool) in toolNames.indexed)
                UiTag(
                  tool,
                  key: ValueKey('chat-tool-call-$idx-$tool'),
                  icon: LucideIcons.check,
                  tone: UiNodeTone.done,
                ),
            ],
          ),
      ],
      body: text.isNotEmpty
          ? SelectionArea(child: UiAssistantMarkdown(text))
          : const SizedBox.shrink(),
      below: [
        for (final embed in embeds)
          SkillBundleCard(
            embed: embed,
            installed:
                widget.isSkillEmbedInstalled?.call(
                  embed.targetId ?? embed.title,
                ) ??
                false,
            onInstall: widget.onInstallSkillEmbed,
          ),
        if (threadReplyCount > 0 &&
            entryId != null &&
            widget.onOpenSubThread != null)
          _buildSubThreadPill(c, entryId, threadReplyCount),
        if (reactions.isNotEmpty) _buildReactionRow(c, reactions),
        if (trimmedError != null && trimmedError.isNotEmpty)
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
            decoration: BoxDecoration(
              color: c.errorBg,
              borderRadius: BorderRadius.circular(UiRadius.sm),
              border: Border.all(color: c.error.withValues(alpha: 0.35)),
            ),
            child: Text(
              trimmedError,
              maxLines: 3,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(12.5, color: c.error, height: 1.35),
            ),
          ),
      ],
    );
  }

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

  Widget _buildComposerDock(
    BuildContext context,
    UiColors c,
    ChatThreadPageDto? page,
    ChatShelfThreadDto? thread,
  ) {
    final ctrl = widget.controller;
    final busy = ctrl.isRunBusy;
    final showModelPicker = thread == null || thread.kind != ChatThreadKind.dm;
    final placeholder = thread == null || thread.kind == ChatThreadKind.ino
        ? 'Ask anything…'
        : 'Message ${thread.title}…';
    final canAttach = _uploader != null && !_uploadingAttachment;
    final slashItems = _matchingSlashCommands(thread, page);
    final hasBlockedPrompt =
        widget.dockedPrompt != null || (page?.blocked == true);

    if (hasBlockedPrompt && !_chattingAboutPrompt) {
      final promptWidget =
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
          );
      return Container(
        decoration: BoxDecoration(
          gradient: LinearGradient(
            begin: Alignment.topCenter,
            end: Alignment.bottomCenter,
            colors: [c.surfacePage.withValues(alpha: 0), c.surfacePage],
            stops: const [0.0, 0.35],
          ),
        ),
        padding: const EdgeInsets.fromLTRB(16, 10, 16, 14),
        child: Align(
          alignment: Alignment.bottomCenter,
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 760),
            child: UiFadeThroughTransition(
              contentKey: 'docked-prompt',
              child: promptWidget,
            ),
          ),
        ),
      );
    }

    return Container(
      decoration: BoxDecoration(
        gradient: LinearGradient(
          begin: Alignment.topCenter,
          end: Alignment.bottomCenter,
          colors: [c.surfacePage.withValues(alpha: 0), c.surfacePage],
          stops: const [0.0, 0.35],
        ),
      ),
      padding: const EdgeInsets.fromLTRB(16, 10, 16, 14),
      child: Align(
        alignment: Alignment.bottomCenter,
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 760),
          child: UiFadeThroughTransition(
            contentKey: 'composer-dock',
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (hasBlockedPrompt && _chattingAboutPrompt) ...[
                  PromptWaitingBanner(
                    title: 'Needs your response',
                    onResume: () =>
                        setState(() => _chattingAboutPrompt = false),
                  ),
                  const SizedBox(height: 8),
                ],
                if (slashItems.isNotEmpty) ...[
                  _SlashCommandMenu(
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
                UiComposerFrame(
                  key: const ValueKey('chat-composer'),
                  focused: _composerFocused,
                  padding: const EdgeInsets.all(8),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      if (_workActive) ...[
                        Padding(
                          padding: const EdgeInsets.fromLTRB(4, 2, 4, 6),
                          child: Row(
                            children: [
                              Expanded(
                                child: LinearProgressIndicator(
                                  value: _workProgress,
                                  minHeight: 4,
                                ),
                              ),
                              const SizedBox(width: 8),
                              Text(
                                _cancellingWork
                                    ? 'Stopping ${_workTitle ?? 'import'}…'
                                    : (_workTotal > 0
                                          ? '${_workTitle ?? 'Importing'} · $_workDone/$_workTotal (${((_workDone / _workTotal).clamp(0.0, 1.0) * 100).round()}%)'
                                          : '${_workTitle ?? 'Importing'}…'),
                                style: UiType.tabularStyle(
                                  11.5,
                                  color: c.textMuted,
                                ),
                              ),
                              if (_workId != null && _workId!.isNotEmpty) ...[
                                const SizedBox(width: 4),
                                UiMixIconButton(
                                  key: const ValueKey('chat-work-cancel'),
                                  icon: LucideIcons.x,
                                  tooltip: 'Stop import',
                                  size: 22,
                                  iconSize: 13,
                                  onPressed: _cancellingWork
                                      ? null
                                      : () => unawaited(_cancelActiveWork()),
                                ),
                              ],
                            ],
                          ),
                        ),
                      ],
                      if (_stagedAttachments.isNotEmpty) ...[
                        Padding(
                          padding: const EdgeInsets.fromLTRB(4, 2, 4, 6),
                          child: Wrap(
                            spacing: 6,
                            runSpacing: 6,
                            children: [
                              for (final att in _stagedAttachments)
                                _AttachmentBadgeChip(
                                  attachment: att,
                                  onRemove: () => setState(
                                    () => _stagedAttachments.removeWhere(
                                      (a) => a.id == att.id,
                                    ),
                                  ),
                                ),
                            ],
                          ),
                        ),
                      ],
                      LayoutBuilder(
                        builder: (context, composerBox) {
                          final maxW = composerBox.hasBoundedWidth
                              ? composerBox.maxWidth
                              : 740.0;
                          final compactComposer = maxW < 480;
                          final modelMaxWidth = compactComposer
                              ? math.max(72.0, math.min(144.0, maxW * 0.34))
                              : math.min(168.0, maxW * 0.28);

                          final attachButton = UiMixIconButton(
                            key: const ValueKey('chat-composer-attach'),
                            icon: LucideIcons.paperclip,
                            tooltip: canAttach
                                ? 'Attach file or image'
                                : (_uploadingAttachment
                                      ? 'Uploading attachment…'
                                      : 'Attach file'),
                            size: compactComposer ? 34 : 38,
                            iconSize: compactComposer ? 17 : 18,
                            onPressed: canAttach
                                ? _pickAndUploadAttachment
                                : null,
                          );

                          final textField = Focus(
                            onKeyEvent: (_, event) {
                              if (event is! KeyDownEvent &&
                                  event is! KeyRepeatEvent) {
                                return KeyEventResult.ignored;
                              }
                              final key = event.logicalKey;
                              if (slashItems.isNotEmpty) {
                                if (key == LogicalKeyboardKey.escape) {
                                  setState(
                                    () => _slashDismissedDraft =
                                        _composerCtrl.text,
                                  );
                                  return KeyEventResult.handled;
                                }
                                if (key == LogicalKeyboardKey.arrowDown) {
                                  setState(
                                    () => _slashSelectedIndex =
                                        (_slashSelectedIndex + 1) %
                                        slashItems.length,
                                  );
                                  return KeyEventResult.handled;
                                }
                                if (key == LogicalKeyboardKey.arrowUp) {
                                  setState(
                                    () => _slashSelectedIndex =
                                        (_slashSelectedIndex -
                                            1 +
                                            slashItems.length) %
                                        slashItems.length,
                                  );
                                  return KeyEventResult.handled;
                                }
                                if (key == LogicalKeyboardKey.enter ||
                                    key == LogicalKeyboardKey.numpadEnter) {
                                  if (event is KeyDownEvent) {
                                    final idx = _slashSelectedIndex.clamp(
                                      0,
                                      slashItems.length - 1,
                                    );
                                    _executeSlashCommand(
                                      slashItems[idx],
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
                            child: NakedTextField(
                              key: const ValueKey('chat-composer-input'),
                              controller: _composerCtrl,
                              focusNode: _composerFocus,
                              minLines: 1,
                              maxLines: 8,
                              style: UiType.textStyle(
                                14,
                                color: c.textStrong,
                                height: 1.5,
                              ),
                              cursorColor: c.accent,
                              onChanged: ctrl.notifyComposerChanged,
                              builder: (context, state, editable) => Padding(
                                padding: EdgeInsets.symmetric(
                                  horizontal: compactComposer ? 6 : 4,
                                  vertical: compactComposer ? 6 : 8,
                                ),
                                child: Stack(
                                  alignment: Alignment.centerLeft,
                                  children: [
                                    if (_composerCtrl.text.isEmpty)
                                      IgnorePointer(
                                        child: Text(
                                          placeholder,
                                          maxLines: 1,
                                          overflow: TextOverflow.ellipsis,
                                          style: UiType.textStyle(
                                            14,
                                            color: c.textSubtle,
                                          ),
                                        ),
                                      ),
                                    editable,
                                  ],
                                ),
                              ),
                            ),
                          );

                          final modelPill = showModelPicker
                              ? ModelPickerButton(
                                  key: const ValueKey(
                                    'chat-composer-model-pill',
                                  ),
                                  models: ctrl.availableModels,
                                  activeModelId: ctrl.activeModelId,
                                  activeModelLabel: ctrl.activeModelLabel,
                                  activeProviderIcon: ctrl.activeProviderIcon,
                                  hasWarning: ctrl.activeModelHasWarning,
                                  maxTriggerWidth: modelMaxWidth,
                                  onSelect: (modelId) => unawaited(
                                    ctrl.selectModel(
                                      modelId,
                                      makeDefault: true,
                                    ),
                                  ),
                                  onPin: (modelId) => unawaited(
                                    ctrl.selectModel(
                                      modelId,
                                      makeDefault: true,
                                    ),
                                  ),
                                  onDownloadLocalModel: widget.session != null
                                      ? (modelId) async {
                                          await widget.session!.callNeuron(
                                            'ai.models',
                                            'main',
                                            'DownloadLocalModel',
                                            [modelId],
                                          );
                                          await ctrl.refreshShelf(silent: true);
                                        }
                                      : null,
                                  onSaveProviderKey: widget.session != null
                                      ? (providerId, apiKey) async {
                                          await widget.session!.callNeuron(
                                            'ai.models',
                                            'main',
                                            'SaveProviderCredential',
                                            [providerId, apiKey],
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
                              : null;

                          final voiceButton = UiVoiceInput(
                            key: const ValueKey('chat-composer-voice-btn'),
                            enabled: !busy && !_uploadingAttachment,
                            label: 'Dictate message',
                            onTranscribe: _transcriber,
                            onDraft: _appendTranscribedDraft,
                          );

                          final submitButton = widget.session != null
                              ? ListenableBuilder(
                                  listenable: widget.session!.preferences,
                                  builder: (context, _) =>
                                      _ComposerSubmitButton(
                                        key: const ValueKey(
                                          'chat-composer-send-btn',
                                        ),
                                        busy: busy,
                                        enabled: _canSend,
                                        submitLabel: widget
                                            .session!
                                            .preferences
                                            .value
                                            .composerSubmitLabel,
                                        onSend: _submit,
                                        onStop: () => unawaited(ctrl.stopRun()),
                                      ),
                                )
                              : _ComposerSubmitButton(
                                  key: const ValueKey('chat-composer-send-btn'),
                                  busy: busy,
                                  enabled: _canSend,
                                  submitLabel: null,
                                  onSend: _submit,
                                  onStop: () => unawaited(ctrl.stopRun()),
                                );

                          if (compactComposer) {
                            return Column(
                              mainAxisSize: MainAxisSize.min,
                              crossAxisAlignment: CrossAxisAlignment.stretch,
                              children: [
                                textField,
                                const SizedBox(height: 4),
                                Row(
                                  children: [
                                    attachButton,
                                    if (modelPill != null) ...[
                                      const SizedBox(width: 4),
                                      Expanded(
                                        child: Align(
                                          alignment: Alignment.centerLeft,
                                          child: modelPill,
                                        ),
                                      ),
                                    ] else
                                      const Spacer(),
                                    const SizedBox(width: 4),
                                    voiceButton,
                                    const SizedBox(width: 4),
                                    submitButton,
                                  ],
                                ),
                              ],
                            );
                          }

                          return Row(
                            crossAxisAlignment: CrossAxisAlignment.end,
                            children: [
                              attachButton,
                              const SizedBox(width: 6),
                              Expanded(child: textField),
                              if (modelPill != null) ...[
                                const SizedBox(width: 4),
                                Flexible(flex: 0, child: modelPill),
                              ],
                              const SizedBox(width: 4),
                              voiceButton,
                              const SizedBox(width: 4),
                              submitButton,
                            ],
                          );
                        },
                      ),
                    ],
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _ComposerSubmitButton extends StatelessWidget {
  const _ComposerSubmitButton({
    super.key,
    required this.busy,
    required this.enabled,
    required this.submitLabel,
    required this.onSend,
    required this.onStop,
  });

  final bool busy;
  final bool enabled;
  final String? submitLabel;
  final VoidCallback onSend;
  final VoidCallback onStop;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final active = busy || enabled;
    final customLabel =
        (!busy && submitLabel != null && submitLabel!.isNotEmpty)
        ? submitLabel
        : null;
    return Tooltip(
      message: busy ? 'Stop reply' : (customLabel ?? 'Send message'),
      child: Opacity(
        opacity: active ? 1.0 : 0.45,
        child: InkWell(
          onTap: busy ? onStop : (enabled ? onSend : null),
          borderRadius: BorderRadius.circular(UiRadius.button),
          child: Container(
            width: customLabel != null ? null : 38,
            height: 38,
            padding: customLabel != null
                ? const EdgeInsets.symmetric(horizontal: 12)
                : null,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: busy ? c.surfaceInk : c.accent,
              borderRadius: BorderRadius.circular(UiRadius.button),
            ),
            child: customLabel != null
                ? Text(
                    customLabel,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w600,
                      color: c.onAccent,
                    ),
                  )
                : Icon(
                    busy ? LucideIcons.square : LucideIcons.arrowUp,
                    size: busy ? 14 : 18,
                    color: busy ? c.onInk : c.onAccent,
                  ),
          ),
        ),
      ),
    );
  }
}

class _AttachmentBadgeChip extends StatelessWidget {
  const _AttachmentBadgeChip({required this.attachment, this.onRemove});

  final ChatAttachmentDto attachment;
  final VoidCallback? onRemove;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final icon = switch (attachment.kind) {
      'image' => LucideIcons.image,
      'voice-note' => LucideIcons.mic,
      _ => LucideIcons.fileText,
    };
    return Container(
      key: ValueKey('chat-attachment-chip:${attachment.id}'),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(UiRadius.sm),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: 13, color: c.accent),
          const SizedBox(width: 6),
          ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 180),
            child: Text(
              attachment.fileName,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                12.5,
                weight: FontWeight.w500,
                color: c.textStrong,
              ),
            ),
          ),
          if (onRemove != null) ...[
            const SizedBox(width: 6),
            InkWell(
              onTap: onRemove,
              child: Icon(LucideIcons.x, size: 13, color: c.textMuted),
            ),
          ],
        ],
      ),
    );
  }
}

class _HeaderMenuRow extends StatelessWidget {
  const _HeaderMenuRow({
    required this.icon,
    required this.label,
    this.danger = false,
  });

  final IconData icon;
  final String label;
  final bool danger;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final color = danger ? c.error : c.textStrong;
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(icon, size: 14, color: danger ? c.error : c.textMuted),
        const SizedBox(width: 10),
        Text(label, style: UiType.textStyle(13, color: color)),
      ],
    );
  }
}

class _MembersSheet extends StatefulWidget {
  const _MembersSheet({
    required this.thread,
    required this.page,
    required this.controller,
  });

  final ChatShelfThreadDto thread;
  final ChatThreadPageDto? page;
  final ChatWorkspaceController controller;

  @override
  State<_MembersSheet> createState() => _MembersSheetState();
}

class _MembersSheetState extends State<_MembersSheet> {
  final Set<String> _selected = {};
  bool _busy = false;

  Future<void> _add() async {
    if (_selected.isEmpty || _busy) return;
    setState(() => _busy = true);
    await widget.controller.addMembers(
      widget.thread.threadId,
      _selected.toList(growable: false),
    );
    if (mounted) Navigator.of(context).pop();
  }

  Future<void> _remove(String account) async {
    if (_busy) return;
    setState(() => _busy = true);
    await widget.controller.removeMember(widget.thread.threadId, account);
    if (mounted) Navigator.of(context).pop();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final members =
        widget.page?.presence?.members ?? const <ChatPresenceMemberDto>[];
    final memberAccounts = {for (final member in members) member.account};
    final candidates = widget.controller.friends.friends
        .where((friend) => !memberAccounts.contains(friend.account))
        .toList(growable: false);

    return AlertDialog(
      backgroundColor: c.surfaceCard,
      title: Text(
        'Members',
        style: UiType.textStyle(
          15,
          weight: FontWeight.w600,
          color: c.textStrong,
        ),
      ),
      content: SizedBox(
        width: 380,
        child: SingleChildScrollView(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            mainAxisSize: MainAxisSize.min,
            children: [
              for (final member in members) ...[
                Row(
                  key: ValueKey('room-member:${member.account}'),
                  children: [
                    UiAvatar(name: member.displayName, size: 28),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        member.isSelf
                            ? '${member.displayName} (you)'
                            : member.displayName,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(13.5, color: c.textStrong),
                      ),
                    ),
                    if (member.isAgent)
                      Text(
                        'Assistant',
                        style: UiType.textStyle(11.5, color: c.textMuted),
                      )
                    else if (!member.isSelf)
                      IconButton(
                        key: ValueKey('room-remove:${member.account}'),
                        tooltip: 'Remove from room',
                        icon: const Icon(LucideIcons.userMinus, size: 15),
                        onPressed: _busy
                            ? null
                            : () => unawaited(_remove(member.account)),
                      ),
                  ],
                ),
                Divider(height: 1, color: c.borderHairline),
              ],
              if (candidates.isNotEmpty) ...[
                const SizedBox(height: 10),
                Text(
                  'Add people',
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: c.textMuted,
                  ),
                ),
                for (final friend in candidates)
                  CheckboxListTile(
                    key: ValueKey('room-add:${friend.account}'),
                    dense: true,
                    contentPadding: EdgeInsets.zero,
                    controlAffinity: ListTileControlAffinity.leading,
                    value: _selected.contains(friend.account),
                    title: Text(
                      friend.displayName,
                      style: UiType.textStyle(13.5, color: c.textStrong),
                    ),
                    subtitle: friend.handle.isEmpty
                        ? null
                        : Text(
                            friend.atHandle,
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
                    onChanged: _busy
                        ? null
                        : (checked) => setState(() {
                            if (checked == true) {
                              _selected.add(friend.account);
                            } else {
                              _selected.remove(friend.account);
                            }
                          }),
                  ),
              ] else
                Padding(
                  padding: const EdgeInsets.only(top: 10),
                  child: Text(
                    'Everyone you know is already here.',
                    style: UiType.textStyle(12.5, color: c.textMuted),
                  ),
                ),
            ],
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: _busy ? null : () => Navigator.of(context).pop(),
          child: const Text('Close'),
        ),
        FilledButton(
          onPressed: _selected.isEmpty || _busy ? null : _add,
          child: Text(_busy ? 'Saving…' : 'Add'),
        ),
      ],
    );
  }
}

class _InoEmptyHero extends StatelessWidget {
  const _InoEmptyHero({required this.singleColumn, required this.onPickPrompt});

  final bool singleColumn;
  final ValueChanged<String> onPickPrompt;

  static const _suggestions = <(IconData, String)>[
    (
      LucideIcons.searchCheck,
      'Audit Settings API keys and report any missing provider credentials',
    ),
    (
      LucideIcons.layoutGrid,
      'Review Marketplace skill bundles and verify BDD test coverage',
    ),
    (
      LucideIcons.gitBranch,
      'Summarize recent codebase changes and highlight architecture risks',
    ),
    (
      LucideIcons.shieldCheck,
      'Inspect PIN-Vault custody posture and open connections',
    ),
  ];

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            const UiInoTile(size: 48),
            const SizedBox(width: 12),
            UiLottie(
              asset: 'assets/lottie/empty_brain.json',
              width: 48,
              height: 48,
              fallbackIcon: 'sparkles',
              fallbackColor: c.accent,
            ),
            const SizedBox(width: 8),
            SizedBox(
              width: 48,
              height: 48,
              child: SvgPicture.asset(
                'assets/illustrations/empty_ino_brain.svg',
              ),
            ),
          ],
        ),
        const SizedBox(height: 16),
        Text(
          'What do you need?',
          key: const ValueKey('ino-empty-hero-title'),
          textAlign: TextAlign.center,
          style: UiType.displayStyle(
            28,
            weight: FontWeight.w800,
            color: c.textStrong,
          ),
        ),
        const SizedBox(height: 8),
        Text(
          'Ask a question, pick a model below, or start with a workflow.',
          textAlign: TextAlign.center,
          style: UiType.textStyle(14, color: c.textMuted, height: 1.5),
        ),
        const SizedBox(height: 24),
        if (singleColumn)
          Column(
            children: [
              for (var i = 0; i < _suggestions.length; i++) ...[
                if (i > 0) const SizedBox(height: 10),
                _SuggestionCard(
                  icon: _suggestions[i].$1,
                  prompt: _suggestions[i].$2,
                  onTap: () => onPickPrompt(_suggestions[i].$2),
                ),
              ],
            ],
          )
        else
          Column(
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    child: _SuggestionCard(
                      icon: _suggestions[0].$1,
                      prompt: _suggestions[0].$2,
                      onTap: () => onPickPrompt(_suggestions[0].$2),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: _SuggestionCard(
                      icon: _suggestions[1].$1,
                      prompt: _suggestions[1].$2,
                      onTap: () => onPickPrompt(_suggestions[1].$2),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 10),
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    child: _SuggestionCard(
                      icon: _suggestions[2].$1,
                      prompt: _suggestions[2].$2,
                      onTap: () => onPickPrompt(_suggestions[2].$2),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: _SuggestionCard(
                      icon: _suggestions[3].$1,
                      prompt: _suggestions[3].$2,
                      onTap: () => onPickPrompt(_suggestions[3].$2),
                    ),
                  ),
                ],
              ),
            ],
          ),
      ],
    );
  }
}

class _SuggestionCard extends StatefulWidget {
  const _SuggestionCard({
    required this.icon,
    required this.prompt,
    required this.onTap,
  });

  final IconData icon;
  final String prompt;
  final VoidCallback onTap;

  @override
  State<_SuggestionCard> createState() => _SuggestionCardState();
}

class _SuggestionCardState extends State<_SuggestionCard> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final duration = UiMotion.effectiveDuration(context, t.fast);

    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: widget.onTap,
        child: AnimatedContainer(
          duration: duration,
          curve: t.ease,
          transform: Matrix4.translationValues(0, _hover ? -1 : 0, 0),
          constraints: const BoxConstraints(minHeight: 68),
          padding: const EdgeInsets.all(14),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(UiRadius.card),
            border: Border.all(
              color: _hover ? c.borderInput : c.borderHairline,
            ),
            boxShadow: _hover ? UiShadows.sm(c) : null,
          ),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Padding(
                padding: const EdgeInsets.only(top: 2),
                child: Icon(
                  widget.icon,
                  size: 17,
                  color: _hover ? c.accent : c.textMuted,
                ),
              ),
              const SizedBox(width: 10),
              Expanded(
                child: Text(
                  widget.prompt,
                  style: UiType.textStyle(14, color: c.textBody, height: 1.4),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _SlashCommandItem {
  const _SlashCommandItem({required this.command, required this.description});

  final String command;
  final String description;
}

class _SlashCommandMenu extends StatelessWidget {
  const _SlashCommandMenu({
    required this.items,
    required this.selectedIndex,
    required this.onSelect,
  });

  final List<_SlashCommandItem> items;
  final int selectedIndex;
  final ValueChanged<_SlashCommandItem> onSelect;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return UiAcrylicSurface(
      key: const ValueKey('chat-slash-menu'),
      radius: UiRadius.button,
      shadows: UiShadows.xl(c),
      padding: const EdgeInsets.symmetric(vertical: 6, horizontal: 6),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          for (var i = 0; i < items.length; i++)
            InkWell(
              key: ValueKey('slash-cmd:${items[i].command}'),
              borderRadius: BorderRadius.circular(UiRadius.xs),
              onTap: () => onSelect(items[i]),
              child: Container(
                height: 32,
                padding: const EdgeInsets.symmetric(horizontal: 10),
                decoration: BoxDecoration(
                  color: i == selectedIndex
                      ? c.accentTint
                      : UiColors.transparent,
                  borderRadius: BorderRadius.circular(UiRadius.xs),
                ),
                child: Row(
                  children: [
                    SizedBox(
                      width: 80,
                      child: Text(
                        items[i].command,
                        style: UiType.textStyle(
                          13,
                          weight: FontWeight.w600,
                          color: i == selectedIndex ? c.accent : c.textStrong,
                        ),
                      ),
                    ),
                    Expanded(
                      child: Text(
                        items[i].description,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(13, color: c.textMuted),
                      ),
                    ),
                  ],
                ),
              ),
            ),
        ],
      ),
    );
  }
}
