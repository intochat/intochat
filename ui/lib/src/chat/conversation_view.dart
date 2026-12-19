import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart' hide Focus;

import '../calls/call_api.dart';
import '../calls/call_overlay_shell.dart';
import '../composition/shell_activation.dart';
import '../core/friendly_error_formatter.dart';
import '../core/mention_parser.dart';
import '../design/patterns/patterns.dart';
import '../design/stage/prompt_dock.dart';
import '../design/stage/split_stage_canvas.dart';
import '../design/stage/voice_huddle_strip.dart';
import '../nodes/actions/button_nodes.dart';
import '../nodes/feedback/empty_and_error_nodes.dart';
import '../nodes/node_context.dart';
import '../primitives/primitives.dart';
import '../theme/colors/ui_colors.dart';
import '../theme/tokens/ui_tokens.dart';
import '../wire/wire.dart';
import 'conversation_controller.dart';
import 'picked_file_bytes.dart';
import 'widgets/chat_conversation_dock.dart';
import 'widgets/chat_conversation_header.dart';
import 'widgets/chat_conversation_timeline.dart';
import 'widgets/chat_timeline_helpers.dart';

/// Declarative conversation surface rendered from a `ConversationNode`.
///
/// Holds only ephemeral client interaction state (composer draft, focus, and
/// scroll position); all session state lives in the C# brain.
class ConversationView extends StatefulWidget {
  const ConversationView({
    super.key,
    required this.node,
    required this.ctx,
    this.onErrorAction,
    this.models,
    this.activeModelId,
    this.selectModel,
    this.pinModel,
    this.readAloud = false,
    this.conversationKey,
    this.talkConversation,
    this.deltas,
    this.readConversation,
    this.title,
    this.presence,
    this.avatarKind,
    this.dockedPrompt,
    this.stagePane,
    this.stageTitle,
    this.stageAgentHandle,
    this.onStagePopOut,
    this.onStageClose,
    this.huddleStrip,
    this.callApi,
    this.giReceipts,
    this.onInhibitAndRetry,
    this.onExportSkill,
  });

  final Map<String, UiGiTurnReceipt>? giReceipts;
  final Future<void> Function(MessageNode message, UiGiTurnReceipt receipt)?
  onInhibitAndRetry;
  final void Function(MessageNode message, UiGiTurnReceipt receipt)?
  onExportSkill;
  final CallApi? callApi;
  final VoiceHuddleStrip? huddleStrip;
  final DockedPromptComposer? dockedPrompt;
  final Widget? stagePane;
  final String? stageTitle;
  final String? stageAgentHandle;
  final VoidCallback? onStagePopOut;
  final VoidCallback? onStageClose;
  final String? title;
  final String? presence;
  final String? avatarKind;
  final ConversationNode node;
  final NodeContext ctx;
  final VoidCallback? onErrorAction;
  final List<ModelChoice>? models;
  final String? activeModelId;
  final ModelSelectNode? selectModel;
  final ModelSelectNode? pinModel;
  final bool readAloud;
  final String? conversationKey;
  final String? talkConversation;
  final Stream<Map<String, dynamic>>? deltas;
  final Future<Map<String, dynamic>?> Function()? readConversation;

  @visibleForTesting
  static bool isStallOrTimeoutError(ErrorLineNode error) =>
      isChatStallOrTimeoutError(error);

  @visibleForTesting
  static List<MessageNode> deduplicateTimelineMessages(
    List<MessageNode> messages, {
    Map<String, DateTime>? seenAt,
    DateTime? now,
    Duration window = const Duration(seconds: 2),
  }) => deduplicateChatTimelineMessages(
    messages,
    seenAt: seenAt,
    now: now,
    window: window,
  );

  @override
  State<ConversationView> createState() => _ConversationViewState();
}

class _ConversationViewState extends State<ConversationView> {
  static const double _maxColumnWidth = 760;

  final _controller = TextEditingController();
  final _composerFocus = FocusNode(debugLabel: 'ConversationComposer');
  final _dockFocus = FocusNode(debugLabel: 'ConversationWaitingDock');
  final _scrollController = ScrollController();

  bool _submitting = false;
  bool _submitInFlight = false;
  bool _hadWaiting = false;
  bool _suppressWaitingDefault = false;
  bool _chattingAboutWaiting = false;
  String _lastDraftText = '';
  int? _mentionDismissOffset;
  int _mentionSelectedIndex = 0;

  late final ConversationController _conversation;
  final List<AttachmentNode> _stagedAttachments = <AttachmentNode>[];
  final Map<String, DateTime> _messageFirstSeenAt = <String, DateTime>{};
  bool _uploadingAttachment = false;
  bool _startingCall = false;
  bool _lastCallVideoEnabled = false;
  FriendlyError? _callPlanError;
  String? _optimisticModelId;

  @override
  void initState() {
    super.initState();
    _hadWaiting = widget.node.waiting != null;
    _conversation = ConversationController(
      messages: widget.node.messages,
      deltas: widget.deltas,
      readConversation: widget.readConversation,
      createAudioOut: widget.ctx.createAudioOut,
      createMicStream: widget.ctx.createMicStream,
      speak: widget.ctx.speak,
      talk: widget.ctx.talk,
      talkConversation: widget.talkConversation,
    )..addListener(_refresh);
    _composerFocus.addListener(_refresh);
    _controller.addListener(_onDraftChange);
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted && widget.node.waiting != null && !_suppressWaitingDefault) {
        PromptKeys.focus(_dockFocus);
      }
    });
  }

  @override
  void didUpdateWidget(covariant ConversationView oldWidget) {
    super.didUpdateWidget(oldWidget);
    _conversation.update(
      messages: widget.node.messages,
      deltas: widget.deltas,
      readConversation: widget.readConversation,
      createAudioOut: widget.ctx.createAudioOut,
      createMicStream: widget.ctx.createMicStream,
      speak: widget.ctx.speak,
      talk: widget.ctx.talk,
      talkConversation: widget.talkConversation,
    );
    if (widget.activeModelId != oldWidget.activeModelId ||
        widget.conversationKey != oldWidget.conversationKey) {
      _optimisticModelId = null;
    }
    if (widget.conversationKey != oldWidget.conversationKey) {
      _callPlanError = null;
    }
    final hasWaiting = widget.node.waiting != null;
    if (hasWaiting && !_hadWaiting) {
      final hasDraft = _controller.text.isNotEmpty;
      _suppressWaitingDefault = hasDraft;
      if (!hasDraft) {
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (mounted &&
              widget.node.waiting != null &&
              !_suppressWaitingDefault) {
            PromptKeys.focus(_dockFocus);
          }
        });
      }
    } else if (!hasWaiting && _hadWaiting) {
      _suppressWaitingDefault = false;
      _chattingAboutWaiting = false;
    }
    _hadWaiting = hasWaiting;

    final addedMessage =
        widget.node.messages.length > oldWidget.node.messages.length ||
        (widget.node.messages.isNotEmpty &&
            oldWidget.node.messages.isNotEmpty &&
            widget.node.messages.last.id != oldWidget.node.messages.last.id);
    if (addedMessage &&
        _scrollController.hasClients &&
        _scrollController.offset <= 64) {
      final duration = UiMotion.effectiveDuration(
        context,
        UiTokens.of(context).fast,
      );
      if (duration == Duration.zero) {
        _scrollController.jumpTo(0);
      } else {
        unawaited(
          _scrollController.animateTo(
            0,
            duration: duration,
            curve: UiTokens.of(context).ease,
          ),
        );
      }
    }
  }

  @override
  void dispose() {
    _conversation
      ..removeListener(_refresh)
      ..dispose();
    _composerFocus.removeListener(_refresh);
    _controller.removeListener(_onDraftChange);
    _controller.dispose();
    _composerFocus.dispose();
    _dockFocus.dispose();
    _scrollController.dispose();
    super.dispose();
  }

  void _refresh() {
    if (mounted) setState(() {});
  }

  void _onDraftChange() {
    final currentText = _controller.text;
    if (currentText != _lastDraftText) {
      _lastDraftText = currentText;
      _mentionDismissOffset = null;
      _mentionSelectedIndex = 0;
    }
    _refresh();
  }

  ActiveMentionToken? _activeMentionToken() => parseActiveMentionToken(
    _controller.text,
    _controller.selection,
    dismissedOffset: _mentionDismissOffset,
  );

  List<String> _mentionCandidates(String query) =>
      resolveMentionCandidates(widget.node.messages, query);

  void _insertMention(ActiveMentionToken token, String handle) {
    final replacement = '@$handle ';
    final next = _controller.text.replaceRange(
      token.start,
      token.end,
      replacement,
    );
    _lastDraftText = next;
    _mentionDismissOffset = null;
    _mentionSelectedIndex = 0;
    _controller.value = TextEditingValue(
      text: next,
      selection: TextSelection.collapsed(
        offset: token.start + replacement.length,
      ),
    );
    _composerFocus.requestFocus();
  }

  void _appendDictationDraft(String text) {
    final next = appendChatDraftText(_controller.text, text);
    if (next == null) return;
    _controller.value = TextEditingValue(
      text: next,
      selection: TextSelection.collapsed(offset: next.length),
    );
    _composerFocus.requestFocus();
  }

  bool get _composerEnabled =>
      widget.node.composer.enabled &&
      widget.ctx.interactive &&
      !_submitting &&
      !_uploadingAttachment;

  Future<void> _pickAttachment() async {
    final uploader = widget.ctx.uploadAttachment;
    if (uploader == null || _uploadingAttachment) return;
    setState(() => _uploadingAttachment = true);
    try {
      final result = await OsFilePicker.pickFiles(context, withData: true);
      final picked = result?.files.firstOrNull;
      if (picked == null || !mounted) return;
      final bytes = await resolvePickedFileBytes(picked);
      if (bytes == null || !mounted) return;
      final uploaded = await uploader(
        bytes,
        picked.name,
        mediaType: mediaTypeForFileName(picked.name),
      );
      if (mounted) setState(() => _stagedAttachments.add(uploaded));
    } catch (error) {
      if (mounted) {
        ScaffoldMessenger.of(context)
            .showSnackBar(SnackBar(content: Text('Could not attach: $error')));
      }
    } finally {
      if (mounted) setState(() => _uploadingAttachment = false);
    }
  }

  Future<void> _sendVoiceNote(Uint8List audio, String mimeType) async {
    final uploader = widget.ctx.uploadAttachment;
    if (uploader == null || !mounted) return;
    setState(() => _uploadingAttachment = true);
    try {
      final ext = audioExtensionForMime(mimeType);
      final pcmBytes = audio.length > 44 ? audio.length - 44 : audio.length;
      final durationMs = ((pcmBytes / 32000.0) * 1000).round().clamp(
        500,
        300000,
      );
      final uploaded = await uploader(
        audio,
        'voice-note-${DateTime.now().millisecondsSinceEpoch}$ext',
        mediaType: mimeType,
        isVoiceNote: true,
        durationMs: durationMs,
      );
      if (mounted) setState(() => _stagedAttachments.add(uploaded));
    } catch (error) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text('Could not upload voice clip: $error')),
        );
      }
    } finally {
      if (mounted) setState(() => _uploadingAttachment = false);
    }
    if (mounted && _stagedAttachments.isNotEmpty) await _submit();
  }

  Future<void> _submit() async {
    if (_submitInFlight || !_composerEnabled) return;
    final draft = _controller.text;
    final staged = List<AttachmentNode>.of(_stagedAttachments);
    if (draft.trim().isEmpty && staged.isEmpty) return;

    _submitInFlight = true;
    setState(() => _submitting = true);
    try {
      if (staged.isNotEmpty) {
        final sent = await _conversation.sendWithAttachments(
          draft: draft,
          attachments: staged,
          explicitSend: widget.ctx.sendWithAttachments,
          callNeuron: widget.ctx.callNeuron,
          conversationKey: widget.conversationKey ?? widget.talkConversation,
        );
        if (!sent) {
          if (mounted) {
            ScaffoldMessenger.of(context).showSnackBar(
              const SnackBar(
                content: Text('Attachments are not supported in this view.'),
              ),
            );
          }
          return;
        }
        if (mounted) {
          if (_controller.text == draft) _controller.clear();
          setState(() => _stagedAttachments.clear());
        }
        return;
      }

      if (draft.trim().isEmpty) return;
      final composer = widget.node.composer;
      final sent = await pressCommand(
        composer.key,
        composer.onSubmit,
        widget.ctx,
        mounted ? context : null,
        value: draft,
      );
      if (sent == ActivationOutcome.accepted &&
          mounted &&
          _controller.text == draft) {
        _mentionDismissOffset = null;
        _mentionSelectedIndex = 0;
        _lastDraftText = '';
        _controller.clear();
      }
    } finally {
      _submitInFlight = false;
      if (mounted) setState(() => _submitting = false);
    }
  }

  void _activateStop() {
    final stop = widget.node.stop;
    if (stop == null || !stop.enabled || !widget.ctx.interactive) return;
    unawaited(pressCommand(stop.key, stop.command, widget.ctx, context));
  }

  Future<void> _selectModel(ModelSelectNode picker, String modelId) async {
    final trimmed = modelId.trim();
    if (!widget.ctx.interactive || trimmed.isEmpty) return;
    final previous = _optimisticModelId;
    final choice = widget.models?.where((c) => c.id == trimmed).firstOrNull;
    if (choice != null && choice.available && mounted) {
      setState(() => _optimisticModelId = trimmed);
    }
    final outcome = await pressCommand(
      picker.key,
      picker.onSubmit,
      widget.ctx,
      mounted ? context : null,
      value: trimmed,
    );
    if (outcome != ActivationOutcome.accepted &&
        mounted &&
        _optimisticModelId == trimmed) {
      setState(() => _optimisticModelId = previous);
    }
  }

  KeyEventResult _handleConversationKey(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent ||
        event.logicalKey != LogicalKeyboardKey.escape) {
      return KeyEventResult.ignored;
    }
    final stop = widget.node.stop;
    if (stop != null && stop.enabled && widget.ctx.interactive) {
      _activateStop();
      return KeyEventResult.handled;
    }
    if (_conversation.voiceSession != null) {
      _conversation.closeVoiceMode();
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  KeyEventResult _handleComposerKey(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent && event is! KeyRepeatEvent) {
      return KeyEventResult.ignored;
    }
    final key = event.logicalKey;
    final activeMention = _activeMentionToken();
    if (activeMention != null) {
      final candidates = _mentionCandidates(activeMention.query);
      if (candidates.isNotEmpty) {
        if (key == LogicalKeyboardKey.escape) {
          setState(() => _mentionDismissOffset = activeMention.start);
          return KeyEventResult.handled;
        }
        if (key == LogicalKeyboardKey.arrowDown) {
          setState(
            () => _mentionSelectedIndex =
                (_mentionSelectedIndex + 1) % candidates.length,
          );
          return KeyEventResult.handled;
        }
        if (key == LogicalKeyboardKey.arrowUp) {
          setState(
            () => _mentionSelectedIndex =
                (_mentionSelectedIndex - 1 + candidates.length) %
                candidates.length,
          );
          return KeyEventResult.handled;
        }
        if (key == LogicalKeyboardKey.tab ||
            ((key == LogicalKeyboardKey.enter ||
                    key == LogicalKeyboardKey.numpadEnter) &&
                !HardwareKeyboard.instance.isShiftPressed)) {
          if (event is KeyDownEvent) {
            final idx = _mentionSelectedIndex.clamp(0, candidates.length - 1);
            _insertMention(activeMention, candidates[idx]);
          }
          return KeyEventResult.handled;
        }
      }
    }
    if ((key == LogicalKeyboardKey.enter ||
            key == LogicalKeyboardKey.numpadEnter) &&
        !HardwareKeyboard.instance.isShiftPressed) {
      if (event is KeyDownEvent) unawaited(_submit());
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  String get _title {
    final title = widget.title?.trim();
    return title == null || title.isEmpty ? 'Chat' : title;
  }

  String? get _talkConversation {
    final raw = widget.talkConversation?.trim();
    return raw != null && raw.isNotEmpty && widget.ctx.talk != null
        ? raw
        : null;
  }

  String? get _canonicalConversationId {
    final talk = widget.talkConversation?.trim();
    if (talk != null && talk.isNotEmpty) return talk;
    return stripConversationsPrefix(widget.conversationKey);
  }

  Future<void> _startCall({required bool videoEnabled}) async {
    if (_startingCall) return;
    setState(() {
      _startingCall = true;
      _lastCallVideoEnabled = videoEnabled;
      _callPlanError = null;
    });
    try {
      final result = await executeCallLaunch(
        context: context,
        api: widget.callApi,
        conversationId: _canonicalConversationId,
        callTitle: _title,
        videoEnabled: videoEnabled,
        includeIno: true,
        talkFallbackId: _talkConversation,
        talkConnector: widget.ctx.talk,
        createMicStream: widget.ctx.createMicStream,
        createAudioOut: widget.ctx.createAudioOut,
      );
      if (mounted && result.error != null) {
        setState(() => _callPlanError = result.error);
      }
    } finally {
      if (mounted) setState(() => _startingCall = false);
    }
  }

  Future<void> _handleInhibitAndRetry(
    MessageNode message,
    UiGiTurnReceipt receipt,
  ) async {
    if (widget.onInhibitAndRetry != null) {
      await widget.onInhibitAndRetry!(message, receipt);
      return;
    }
    final skillId = resolveGiReceiptSkillId(message, receipt);
    if (widget.ctx.callNeuron != null) {
      await widget.ctx.callNeuron!(
        'ai.decision-gate',
        'main',
        'InhibitSkillHeadAsync',
        [skillId, true],
      );
    }
    final retry = message.retry;
    if (retry != null && retry.enabled && widget.ctx.interactive && mounted) {
      await pressCommand(retry.key, retry.command, widget.ctx, context);
    }
  }

  void _handleExportSkill(MessageNode message, UiGiTurnReceipt receipt) {
    if (widget.onExportSkill != null) {
      widget.onExportSkill!(message, receipt);
      return;
    }
    final skillId = resolveGiReceiptSkillId(message, receipt);
    widget.ctx.onActivate?.call(
      WorkspaceAppActivation(
        application: 'creator',
        operation: 'open',
        input: 'export-skill:$skillId',
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final messages = widget.node.messages;
    final error = widget.node.error;
    final empty = widget.node.empty;
    final waiting = widget.node.waiting;
    final hasTimelineEntries = messages.isNotEmpty || error != null;
    final activeMention = _activeMentionToken();
    final mentionCandidates = activeMention != null
        ? _mentionCandidates(activeMention.query)
        : const <String>[];

    final header = ChatConversationHeader(
      title: _title,
      presence: widget.presence,
      avatarKind: widget.avatarKind,
      composer: widget.node.composer,
      ctx: widget.ctx,
      models: widget.models ?? const <ModelChoice>[],
      activeModelId: widget.activeModelId,
      optimisticModelId: _optimisticModelId,
      selectModel: widget.selectModel,
      pinModel: widget.pinModel,
      onSelectModel: (picker, id) => unawaited(_selectModel(picker, id)),
      talkConversation: _talkConversation,
      callApi: widget.callApi,
      inCall: _conversation.voiceSession != null,
      startingCall: _startingCall,
      callPlanError: _callPlanError,
      onStartCall: ({required videoEnabled}) =>
          unawaited(_startCall(videoEnabled: videoEnabled)),
      onRetryCall: () =>
          unawaited(_startCall(videoEnabled: _lastCallVideoEnabled)),
      onDismissCallError: () => setState(() => _callPlanError = null),
    );

    final dock = ChatConversationDock(
      maxColumnWidth: _maxColumnWidth,
      node: widget.node,
      ctx: widget.ctx,
      controller: _controller,
      composerFocus: _composerFocus,
      dockFocus: _dockFocus,
      composerEnabled: _composerEnabled,
      submitting: _submitting,
      uploadingAttachment: _uploadingAttachment,
      suppressWaitingDefault: _suppressWaitingDefault,
      chattingAboutWaiting: _chattingAboutWaiting,
      stagedAttachments: _stagedAttachments,
      activeMention: activeMention,
      mentionCandidates: mentionCandidates,
      mentionSelectedIndex: _mentionSelectedIndex,
      dockedPrompt: widget.dockedPrompt,
      onChatAboutWaiting: () {
        setState(() => _chattingAboutWaiting = true);
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (mounted) _composerFocus.requestFocus();
        });
      },
      onReturnToWaiting: () {
        setState(() => _chattingAboutWaiting = false);
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (mounted) PromptKeys.focus(_dockFocus);
        });
      },
      onStop: _activateStop,
      onInsertMention: _insertMention,
      onRemoveStagedAttachment: (i) =>
          setState(() => _stagedAttachments.removeAt(i)),
      onPickAttachment: () => unawaited(_pickAttachment()),
      onComposerKey: _handleComposerKey,
      onDictationDraft: _appendDictationDraft,
      onSendVoiceNote: _sendVoiceNote,
      onSubmit: () => unawaited(_submit()),
    );

    final content = ColoredBox(
      color: c.surfacePage,
      child: LayoutBuilder(
        builder: (context, box) {
          if (box.hasBoundedHeight && box.maxHeight < 220) {
            return SingleChildScrollView(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                mainAxisSize: MainAxisSize.min,
                children: [
                  header,
                  if (widget.huddleStrip != null) widget.huddleStrip!,
                  dock,
                ],
              ),
            );
          }
          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              header,
              if (widget.huddleStrip != null) widget.huddleStrip!,
              Expanded(
                child: UiFadeThroughTransition(
                  contentKey: hasTimelineEntries,
                  child: hasTimelineEntries
                      ? ChatConversationTimeline(
                          scrollController: _scrollController,
                          maxColumnWidth: _maxColumnWidth,
                          messages: messages,
                          error: error,
                          messageFirstSeenAt: _messageFirstSeenAt,
                          models: widget.models,
                          conversation: _conversation,
                          ctx: widget.ctx,
                          readAloud: widget.readAloud,
                          giReceipts: widget.giReceipts,
                          onErrorAction: widget.onErrorAction,
                          onSwitchToSpark: widget.selectModel != null
                              ? () => unawaited(
                                  _selectModel(
                                    widget.selectModel!,
                                    resolveFreeSparkModelId(widget.models),
                                  ),
                                )
                              : null,
                          onInhibitAndRetry: (msg, receipt) =>
                              unawaited(_handleInhibitAndRetry(msg, receipt)),
                          onExportSkill: _handleExportSkill,
                        )
                      : (empty != null
                            ? renderEmptyState(empty, widget.ctx.deeper())
                            : const SizedBox.shrink()),
                ),
              ),
              dock,
            ],
          );
        },
      ),
    );

    final withStage = SplitStageCanvas(
      chatPane: content,
      stagePane: widget.stagePane,
      documentTitle: widget.stageTitle,
      activeAgentHandle: widget.stageAgentHandle,
      onPopOut: widget.onStagePopOut,
      onClose: widget.onStageClose,
    );

    return Focus(
      autofocus: waiting == null,
      onKeyEvent: _handleConversationKey,
      child: LayoutBuilder(
        builder: (context, constraints) => constraints.hasBoundedHeight
            ? withStage
            : SizedBox(height: 460, child: withStage),
      ),
    );
  }
}
