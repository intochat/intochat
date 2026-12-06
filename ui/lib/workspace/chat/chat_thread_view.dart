import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/chat/model_picker.dart';
import '../../src/core/friendly_error_banner.dart';
import '../../src/design/patterns/session_patterns.dart';
import '../../src/design/patterns/ui_avatar.dart';
import '../../src/primitives/display_primitives.dart';
import '../../src/primitives/icon_button.dart';
import '../../src/theme/ui_colors.dart';
import '../../src/theme/ui_shadows.dart';
import '../../src/theme/ui_theme.dart';
import '../../src/theme/ui_tokens.dart';
import 'call_summary_card.dart';
import 'chat_call_coordinator.dart';
import 'chat_workspace_client.dart';
import 'chat_workspace_controller.dart';
import 'domain/active_run.dart';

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
    this.onAttach,
  });

  final ChatWorkspaceController controller;
  final ChatCallCoordinator callCoordinator;
  final bool showSidebarToggle;
  final VoidCallback onToggleSidebar;
  final ValueChanged<ChatShelfThreadDto> onRenameThread;
  final VoidCallback? onAttach;

  @override
  State<ChatThreadView> createState() => _ChatThreadViewState();
}

class _ChatThreadViewState extends State<ChatThreadView> {
  final _composerCtrl = TextEditingController();
  final _composerFocus = FocusNode();
  final _scrollCtrl = ScrollController();
  bool _composerFocused = false;
  String? _copiedEntryId;

  @override
  void initState() {
    super.initState();
    _composerFocus.addListener(() {
      if (mounted && _composerFocused != _composerFocus.hasFocus) {
        setState(() => _composerFocused = _composerFocus.hasFocus);
      }
    });
  }

  @override
  void dispose() {
    _composerCtrl.dispose();
    _composerFocus.dispose();
    _scrollCtrl.dispose();
    super.dispose();
  }

  void _submit() {
    final text = _composerCtrl.text.trim();
    if (text.isEmpty) return;
    _composerCtrl.clear();
    unawaited(widget.controller.sendMessage(text));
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
          if (ctrl.notice != null)
            _NoticeBar(message: ctrl.notice!, onDismiss: ctrl.dismissNotice),
          Expanded(child: _buildTimeline(context, c, page, thread)),
          _buildComposerDock(context, c, page, thread),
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

    return Container(
      key: const ValueKey('chat-thread-header'),
      height: 52,
      padding: const EdgeInsets.symmetric(horizontal: 14),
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
              size: 30,
              iconSize: 16,
              onPressed: widget.onToggleSidebar,
            ),
            const SizedBox(width: 8),
          ],
          if (thread == null || thread.kind == ChatThreadKind.ino)
            const UiInoTile(size: 30)
          else
            UiAvatar(
              name: title,
              size: 30,
              statusIcon: thread.online ? LucideIcons.lock : null,
              statusColor: c.done,
            ),
          const SizedBox(width: 10),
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
          if (canCall && thread != null) ...[
            UiMixIconButton(
              key: const ValueKey('chat-header-voice-call-btn'),
              icon: LucideIcons.phone,
              tooltip: 'Voice call',
              size: 30,
              iconSize: 15,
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
            const SizedBox(width: 4),
            UiMixIconButton(
              key: const ValueKey('chat-header-video-call-btn'),
              icon: LucideIcons.video,
              tooltip: 'Video call',
              size: 30,
              iconSize: 15,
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
          if (thread != null && !thread.isMain) ...[
            const SizedBox(width: 4),
            UiMixIconButton(
              key: const ValueKey('chat-header-pin-btn'),
              icon: thread.pinned ? LucideIcons.pinOff : LucideIcons.pin,
              tooltip: thread.pinned ? 'Unpin' : 'Pin',
              size: 30,
              iconSize: 15,
              onPressed: () => unawaited(widget.controller.togglePin(thread)),
            ),
          ],
          if (thread != null &&
              ((page?.canRename ?? false) ||
                  (page?.canArchive ?? false) ||
                  (page?.canLeave ?? false))) ...[
            const SizedBox(width: 4),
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
                  case 'rename':
                    widget.onRenameThread(thread);
                  case 'archive':
                    unawaited(widget.controller.archiveThread(thread.threadId));
                  case 'leave':
                    unawaited(widget.controller.leaveThread(thread.threadId));
                }
              },
              itemBuilder: (_) => [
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
                width: 30,
                height: 30,
                child: Center(
                  child: Icon(
                    LucideIcons.ellipsis,
                    size: 16,
                    color: c.textMuted,
                  ),
                ),
              ),
            ),
          ],
        ],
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
    final runPhase = ctrl.runPhase;
    final toolCalls = ctrl.activeToolCalls;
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
      return LayoutBuilder(
        builder: (context, constraints) => SingleChildScrollView(
          padding: const EdgeInsets.all(24),
          child: ConstrainedBox(
            constraints: BoxConstraints(
              minHeight: (constraints.maxHeight - 48).clamp(0, double.infinity),
            ),
            child: Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 440),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    if (thread == null || thread.kind == ChatThreadKind.ino)
                      const UiInoTile(size: 44)
                    else
                      UiAvatar(name: thread.title, size: 44),
                    const SizedBox(height: 14),
                    Text(
                      thread?.title ?? 'Ino',
                      textAlign: TextAlign.center,
                      style: UiType.displayStyle(
                        20,
                        weight: FontWeight.w700,
                        color: c.textStrong,
                      ),
                    ),
                    const SizedBox(height: 6),
                    Text(
                      thread == null || thread.kind == ChatThreadKind.ino
                          ? 'Ask a question, pick a model below, or start a voice or video call.'
                          : 'Messages in this conversation are end-to-end encrypted.',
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
    }

    final isRoom = thread?.kind == ChatThreadKind.room;

    return Align(
      alignment: Alignment.topCenter,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 760),
        child: ListView(
          controller: _scrollCtrl,
          padding: const EdgeInsets.fromLTRB(20, 18, 20, 18),
          children: [
            for (final entry in entries) ...[
              _buildEntry(context, c, entry, thread, isRoom: isRoom),
              const SizedBox(height: 14),
            ],
            if (toolCalls.isNotEmpty) ...[
              Wrap(
                spacing: 8,
                runSpacing: 6,
                children: [
                  for (final tc in toolCalls) _ToolCallChip(toolCall: tc),
                ],
              ),
              const SizedBox(height: 10),
            ],
            if (streaming.isNotEmpty) ...[
              _InoReplyBlock(
                text: streaming,
                streaming: true,
                modelLabel: ctrl.activeModelLabel,
              ),
              const SizedBox(height: 14),
            ] else if (runPhase case RunThinking(:final statusText)) ...[
              _InoThinkingRow(label: statusText ?? 'Ino is thinking…'),
              const SizedBox(height: 14),
            ] else if (ctrl.isRunBusy && toolCalls.isEmpty) ...[
              const _InoThinkingRow(label: 'Ino is thinking…'),
              const SizedBox(height: 14),
            ] else if (runPhase case RunFailed(:final message)) ...[
              _InoRunErrorRow(message: message),
              const SizedBox(height: 14),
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
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 540),
          child: Container(
            key: ValueKey('msg-self:${entry.id}'),
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
            decoration: BoxDecoration(
              color: c.bubbleMine,
              borderRadius: const BorderRadius.only(
                topLeft: Radius.circular(18),
                topRight: Radius.circular(18),
                bottomLeft: Radius.circular(18),
                bottomRight: Radius.circular(6),
              ),
            ),
            child: SelectableText(
              entry.text,
              style: UiType.textStyle(14, color: c.onBubbleMine, height: 1.45),
            ),
          ),
        ),
      );
    }

    if (entry.isIno) {
      return Align(
        alignment: Alignment.centerLeft,
        child: _InoReplyBlock(
          key: ValueKey('msg-ino:${entry.id}'),
          text: entry.text,
          modelLabel: entry.modelLabel ?? entry.modelId,
          roomOnly: isRoom && entry.roomOnly,
          errorText: entry.errorText,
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
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 560),
        child: Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            UiAvatar(name: entry.senderName, size: 28),
            const SizedBox(width: 10),
            Flexible(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                mainAxisSize: MainAxisSize.min,
                children: [
                  if (entry.senderName.isNotEmpty) ...[
                    Text(
                      entry.senderName,
                      style: UiType.textStyle(
                        12,
                        weight: FontWeight.w600,
                        color: c.textMuted,
                      ),
                    ),
                    const SizedBox(height: 3),
                  ],
                  Container(
                    key: ValueKey('msg-peer:${entry.id}'),
                    padding: const EdgeInsets.symmetric(
                      horizontal: 14,
                      vertical: 10,
                    ),
                    decoration: BoxDecoration(
                      color: c.surfaceCard,
                      borderRadius: const BorderRadius.only(
                        topLeft: Radius.circular(6),
                        topRight: Radius.circular(18),
                        bottomLeft: Radius.circular(18),
                        bottomRight: Radius.circular(18),
                      ),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: SelectableText(
                      entry.text,
                      style: UiType.textStyle(
                        14,
                        color: c.textStrong,
                        height: 1.45,
                      ),
                    ),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildComposerDock(
    BuildContext context,
    UiColors c,
    ChatThreadPageDto? page,
    ChatShelfThreadDto? thread,
  ) {
    final ctrl = widget.controller;
    final busy = ctrl.isRunBusy;
    final canCall = page?.canCall ?? thread?.canCall ?? false;
    final showModelPicker =
        (thread == null || thread.kind != ChatThreadKind.dm) &&
        (ctrl.availableModels.isNotEmpty || ctrl.activeModelLabel != null);

    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 4, 16, 14),
      child: Align(
        alignment: Alignment.bottomCenter,
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 760),
          child: AnimatedContainer(
            key: const ValueKey('chat-composer'),
            duration: UiMotionTokens.fast,
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(20),
              border: Border.all(
                color: _composerFocused ? c.accent : c.borderInput,
              ),
              boxShadow: _composerFocused
                  ? [
                      BoxShadow(color: c.focus, blurRadius: 0, spreadRadius: 3),
                      ...UiShadows.sm(c),
                    ]
                  : UiShadows.sm(c),
            ),
            padding: const EdgeInsets.fromLTRB(12, 8, 10, 8),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Focus(
                  onKeyEvent: (_, event) {
                    if (event is KeyDownEvent &&
                        event.logicalKey == LogicalKeyboardKey.enter &&
                        !HardwareKeyboard.instance.isShiftPressed) {
                      _submit();
                      return KeyEventResult.handled;
                    }
                    return KeyEventResult.ignored;
                  },
                  child: TextField(
                    key: const ValueKey('chat-composer-input'),
                    controller: _composerCtrl,
                    focusNode: _composerFocus,
                    minLines: 1,
                    maxLines: 5,
                    style: UiType.textStyle(14, color: c.textStrong),
                    cursorColor: c.accent,
                    onChanged: ctrl.notifyComposerChanged,
                    decoration: InputDecoration(
                      isDense: true,
                      border: InputBorder.none,
                      contentPadding: const EdgeInsets.symmetric(
                        horizontal: 4,
                        vertical: 6,
                      ),
                      hintText:
                          thread == null || thread.kind == ChatThreadKind.ino
                          ? 'Message Ino…'
                          : 'Message ${thread.title}…',
                      hintStyle: UiType.textStyle(14, color: c.textMuted),
                    ),
                  ),
                ),
                const SizedBox(height: 6),
                Row(
                  children: [
                    UiMixIconButton(
                      key: const ValueKey('chat-composer-attach'),
                      icon: LucideIcons.paperclip,
                      tooltip: 'Attach file',
                      size: 32,
                      iconSize: 15,
                      onPressed: widget.onAttach,
                    ),
                    const Spacer(),
                    if (showModelPicker) ...[
                      Flexible(
                        child: ModelPickerButton(
                          key: const ValueKey('chat-composer-model-pill'),
                          models: ctrl.availableModels,
                          activeModelId: ctrl.activeModelId,
                          activeModelLabel: ctrl.activeModelLabel,
                          activeProviderIcon: ctrl.activeProviderIcon,
                          hasWarning: ctrl.activeModelHasWarning,
                          maxTriggerWidth: 196,
                          onSelect: (modelId) => unawaited(
                            ctrl.selectModel(modelId, makeDefault: false),
                          ),
                          onPin: (modelId) => unawaited(
                            ctrl.selectModel(modelId, makeDefault: true),
                          ),
                        ),
                      ),
                      const SizedBox(width: 6),
                    ],
                    if (canCall && thread != null) ...[
                      UiMixIconButton(
                        key: const ValueKey('chat-composer-voice-btn'),
                        icon: LucideIcons.mic,
                        tooltip: 'Voice mode',
                        size: 34,
                        iconSize: 16,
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
                    ],
                    _ComposerSubmitButton(
                      key: const ValueKey('chat-composer-send-btn'),
                      busy: busy,
                      sending: ctrl.sending,
                      onSend: _submit,
                      onStop: () => unawaited(ctrl.stopRun()),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _InoReplyBlock extends StatelessWidget {
  const _InoReplyBlock({
    super.key,
    required this.text,
    this.modelLabel,
    this.roomOnly = false,
    this.streaming = false,
    this.errorText,
    this.copied = false,
    this.onCopy,
    this.onRetry,
  });

  final String text;
  final String? modelLabel;
  final bool roomOnly;
  final bool streaming;
  final String? errorText;
  final bool copied;
  final VoidCallback? onCopy;
  final VoidCallback? onRetry;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 680),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          if (roomOnly)
            Padding(
              padding: const EdgeInsets.only(bottom: 4),
              child: Row(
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
                    padding: const EdgeInsets.symmetric(
                      horizontal: 6,
                      vertical: 1,
                    ),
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
            ),
          if (text.isNotEmpty)
            SelectableText(
              text,
              style: UiType.textStyle(14, color: c.textBody, height: 1.55),
            ),
          if (errorText != null && errorText!.trim().isNotEmpty) ...[
            const SizedBox(height: 6),
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
              decoration: BoxDecoration(
                color: c.errorBg,
                borderRadius: BorderRadius.circular(UiRadius.sm),
                border: Border.all(color: c.error.withValues(alpha: 0.35)),
              ),
              child: Text(
                errorText!.trim(),
                maxLines: 3,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(12.5, color: c.error, height: 1.35),
              ),
            ),
          ],
          const SizedBox(height: 6),
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (streaming) ...[
                WorkingSpinner(size: 11, color: c.accent),
                const SizedBox(width: 6),
              ],
              if (modelLabel != null && modelLabel!.trim().isNotEmpty)
                Text(
                  modelLabel!.trim(),
                  style: UiType.textStyle(12, color: c.textMuted),
                ),
              if (!streaming && onCopy != null) ...[
                const SizedBox(width: 8),
                _MicroActionButton(
                  icon: copied ? LucideIcons.check : LucideIcons.copy,
                  tooltip: copied ? 'Copied' : 'Copy reply',
                  onTap: onCopy!,
                ),
              ],
              if (!streaming && onRetry != null) ...[
                const SizedBox(width: 4),
                _MicroActionButton(
                  icon: LucideIcons.rotateCcw,
                  tooltip: 'Regenerate reply',
                  onTap: onRetry!,
                ),
              ],
            ],
          ),
        ],
      ),
    );
  }
}

class _MicroActionButton extends StatelessWidget {
  const _MicroActionButton({
    required this.icon,
    required this.tooltip,
    required this.onTap,
  });

  final IconData icon;
  final String tooltip;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Tooltip(
      message: tooltip,
      child: InkWell(
        onTap: onTap,
        borderRadius: BorderRadius.circular(UiRadius.xs),
        child: Padding(
          padding: const EdgeInsets.all(4),
          child: Icon(icon, size: 13, color: c.textMuted),
        ),
      ),
    );
  }
}

class _ComposerSubmitButton extends StatelessWidget {
  const _ComposerSubmitButton({
    super.key,
    required this.busy,
    required this.sending,
    required this.onSend,
    required this.onStop,
  });

  final bool busy;
  final bool sending;
  final VoidCallback onSend;
  final VoidCallback onStop;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Tooltip(
      message: busy ? 'Stop reply' : 'Send message',
      child: InkWell(
        onTap: busy ? onStop : (sending ? null : onSend),
        borderRadius: BorderRadius.circular(UiRadius.pill),
        child: Container(
          width: 34,
          height: 34,
          alignment: Alignment.center,
          decoration: BoxDecoration(
            color: busy ? c.surfaceInk : c.accent,
            borderRadius: BorderRadius.circular(UiRadius.pill),
          ),
          child: Icon(
            busy ? LucideIcons.square : LucideIcons.arrowUp,
            size: busy ? 13 : 16,
            color: busy ? c.onInk : c.onAccent,
          ),
        ),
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

class _NoticeBar extends StatelessWidget {
  const _NoticeBar({required this.message, required this.onDismiss});

  final String message;
  final VoidCallback onDismiss;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      margin: const EdgeInsets.fromLTRB(16, 8, 16, 0),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 7),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(UiRadius.sm),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        children: [
          Icon(LucideIcons.check, size: 14, color: c.done),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              message,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(12.5, color: c.textStrong),
            ),
          ),
          UiMixIconButton(
            icon: LucideIcons.x,
            tooltip: 'Dismiss',
            size: 22,
            iconSize: 13,
            onPressed: onDismiss,
          ),
        ],
      ),
    );
  }
}

class _InoThinkingRow extends StatelessWidget {
  const _InoThinkingRow({required this.label});

  final String label;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      key: const ValueKey('chat-ino-thinking'),
      mainAxisSize: MainAxisSize.min,
      children: [
        WorkingSpinner(size: 13, color: c.working),
        const SizedBox(width: 8),
        Text(
          label,
          style: UiType.textStyle(13, color: c.textMuted),
        ),
      ],
    );
  }
}

class _ToolCallChip extends StatelessWidget {
  const _ToolCallChip({required this.toolCall});

  final ToolCallState toolCall;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      key: ValueKey('chat-tool-call-${toolCall.id}'),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(UiRadius.pill),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (toolCall.completed)
            Icon(LucideIcons.check, size: 12, color: c.done)
          else
            WorkingSpinner(size: 11, color: c.working),
          const SizedBox(width: 6),
          Text(
            toolCall.name,
            style: UiType.textStyle(12, color: c.textStrong),
          ),
        ],
      ),
    );
  }
}

class _InoRunErrorRow extends StatelessWidget {
  const _InoRunErrorRow({required this.message});

  final String message;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      key: const ValueKey('chat-ino-run-error'),
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(LucideIcons.triangleAlert, size: 14, color: c.error),
        const SizedBox(width: 8),
        Flexible(
          child: Text(
            message,
            style: UiType.textStyle(13, color: c.error),
          ),
        ),
      ],
    );
  }
}
