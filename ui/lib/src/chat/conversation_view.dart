import 'dart:async';

import '../design/stage/prompt_dock.dart';
import '../design/stage/split_stage_canvas.dart';
import '../design/stage/voice_huddle_strip.dart';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart' hide Focus;
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../core/friendly_error_banner.dart';
import '../core/friendly_error_formatter.dart';
import '../core/mention_parser.dart';
import '../primitives/primitives.dart';
import '../design/keys.dart';
import '../composition/shell_activation.dart';
import '../theme/colors/ui_colors.dart';
import '../theme/mix/ui_theme.dart';
import '../theme/tokens/ui_tokens.dart';
import '../nodes/actions/button_nodes.dart';
import '../nodes/feedback/empty_and_error_nodes.dart';

import '../nodes/core/node_common.dart';
import '../nodes/node_context.dart';
import '../nodes/core/node_renderer.dart';
import '../theme/icons/brand_visuals.dart';
import '../wire/wire.dart';
import '../calls/call_api.dart';
import '../calls/call_overlay_shell.dart';
import '../widgets/voice/ui_voice_input.dart';
import 'conversation_controller.dart';
import 'model_label.dart';
import 'model_picker.dart';
import 'picked_file_bytes.dart';
import 'thread_header.dart';
import '../design/patterns/patterns.dart';
import 'ui_copyable_message.dart';
import 'voice_clip_card.dart';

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

  /// Optional per-message GI turn receipts keyed by [MessageNode.id].
  final Map<String, UiGiTurnReceipt>? giReceipts;

  /// Optional override for the inline "Do it differently" (-1.0f inhibition)
  /// action on a compounded GI reply.
  final Future<void> Function(MessageNode message, UiGiTurnReceipt receipt)?
  onInhibitAndRetry;

  /// Optional override for the inline "Export skill" 1-click CreatorApp launch
  /// on a compounded GI reply.
  final void Function(MessageNode message, UiGiTurnReceipt receipt)?
  onExportSkill;

  /// Optional CallApi (`POST /ai/calls/start`, LiveKit rooms & invites).
  final CallApi? callApi;

  /// Optional multi-party Voice Huddle Strip shown at the top of the conversation.
  final VoiceHuddleStrip? huddleStrip;

  /// Optional docked confirmation/approval prompt replacing the composer.
  final DockedPromptComposer? dockedPrompt;

  /// Optional 60% collaborative Split-Stage Canvas beside the active chat column.
  final Widget? stagePane;
  final String? stageTitle;
  final String? stageAgentHandle;
  final VoidCallback? onStagePopOut;
  final VoidCallback? onStageClose;

  /// Who the thread is with, drawn in its header and on a call; null or blank
  /// draws "Chat".
  final String? title;

  /// The line under [title] (for example "online").
  final String? presence;

  /// How the header avatar is drawn: `agent`, `person`, `room` or `squad`.
  final String? avatarKind;

  final ConversationNode node;
  final NodeContext ctx;

  /// Runs the error line's action instead of sending its command (an action
  /// the child's parent decided, which the thread's view does not hold).
  final VoidCallback? onErrorAction;

  /// Model choices shown in the header's model picker.
  final List<ModelChoice>? models;

  /// Wire id of the currently selected model for highlighting in the picker.
  final String? activeModelId;

  /// Sends its command with the chosen model id to switch this conversation.
  final ModelSelectNode? selectModel;

  /// Sends its command with the chosen model id to pin it as the Chat default.
  final ModelSelectNode? pinModel;

  /// When true (and [NodeContext.speak] is available), completed assistant
  /// replies expose a read-aloud control beside the copy action.
  final bool readAloud;

  /// Conversation key (e.g. `conversations/main`) used for submitting staged
  /// attachments even when full-duplex voice mode is unconfigured.
  final String? conversationKey;

  /// Conversation id that can open full-duplex voice mode when [NodeContext.talk]
  /// is available; null hides the header's call button.
  final String? talkConversation;

  /// Ephemeral `TextDelta` signal payloads (`{id, entry, delta, at}`).
  final Stream<Map<String, dynamic>>? deltas;

  /// Reads the full `ConversationView` (`IConversation.Read(sinceRevision: null)`)
  /// when a delta offset indicates a gap.
  final Future<Map<String, dynamic>?> Function()? readConversation;

  static final RegExp _stallTimeoutPattern = RegExp(
    r'timed?\s*out|timeout|took too long|stalled|stall\b|response did not arrive on time|deadline exceeded|IsAlwaysInterleave',
    caseSensitive: false,
  );

  /// Returns true when [error] represents a local-model stall or request
  /// timeout that should render the P4.1 Stall Recovery Card.
  @visibleForTesting
  static bool isStallOrTimeoutError(ErrorLineNode error) {
    final combined = '${error.what} ${error.detail ?? ''}'.trim();
    if (combined.isEmpty) return false;
    return _stallTimeoutPattern.hasMatch(combined);
  }

  static String _normalizeTranscriptText(String text) =>
      text.trim().toLowerCase().replaceAll(RegExp(r'\s+'), ' ');

  static String? _extractTurnKey(String id) {
    final trimmed = id.trim();
    if (trimmed.isEmpty) return null;
    final match = RegExp(
      r'^(?:turn|voice|transcript|said)[:/_-]([A-Za-z0-9_-]+)',
      caseSensitive: false,
    ).firstMatch(trimmed);
    return match?.group(1)?.toLowerCase();
  }

  static bool _isEmptyFailedAssistantStub(MessageNode msg) {
    if (parseMessageRole(msg.role) != WireMessageRole.assistant) return false;
    final status = parseMessageStatus(msg.status);
    if (status != WireMessageStatus.failed &&
        status != WireMessageStatus.interrupted) {
      return false;
    }
    if (msg.text.trim().isNotEmpty) return false;
    if (msg.cards != null && msg.cards!.isNotEmpty) return false;
    if (msg.activities != null && msg.activities!.isNotEmpty) return false;
    if (msg.retry != null) return false;
    if (msg.error != null) return false;
    return true;
  }

  /// Deduplicates timeline messages by exact `msg.id` as well as duplicate
  /// voice transcripts sharing `(turnId / normalizedText)` within a 2s window.
  @visibleForTesting
  static List<MessageNode> deduplicateTimelineMessages(
    List<MessageNode> messages, {
    Map<String, DateTime>? seenAt,
    DateTime? now,
    Duration window = const Duration(seconds: 2),
  }) {
    final clock = now ?? DateTime.now();
    final timestamps = seenAt ?? <String, DateTime>{};
    final seenIds = <String, int>{};
    final seenByTurn = <String, int>{};
    final seenByText = <String, (int index, DateTime at)>{};
    final visibleMessages = <MessageNode>[];

    for (var i = 0; i < messages.length; i++) {
      final msg = messages[i];
      if (_isEmptyFailedAssistantStub(msg)) continue;

      final msgAt = msg.id.isNotEmpty
          ? timestamps.putIfAbsent(msg.id, () => clock)
          : clock;

      if (msg.id.isNotEmpty) {
        final existingIndex = seenIds[msg.id];
        if (existingIndex != null) {
          visibleMessages[existingIndex] = msg;
          continue;
        }
      }

      final normalized = _normalizeTranscriptText(msg.text);
      final role = msg.role.trim().toLowerCase();
      if (normalized.isNotEmpty) {
        final turnId = _extractTurnKey(msg.id);
        if (turnId != null) {
          final turnKey = '$role::$turnId::$normalized';
          final existingTurnIdx = seenByTurn[turnKey];
          if (existingTurnIdx != null) {
            visibleMessages[existingTurnIdx] = msg;
            if (msg.id.isNotEmpty) seenIds[msg.id] = existingTurnIdx;
            continue;
          }
          seenByTurn[turnKey] = visibleMessages.length;
        }

        final textKey = '$role::$normalized';
        final recent = seenByText[textKey];
        if (recent != null && msgAt.difference(recent.$2).abs() <= window) {
          visibleMessages[recent.$1] = msg;
          if (msg.id.isNotEmpty) seenIds[msg.id] = recent.$1;
          continue;
        }
        seenByText[textKey] = (visibleMessages.length, msgAt);
      }

      if (msg.id.isNotEmpty) {
        seenIds[msg.id] = visibleMessages.length;
      }
      visibleMessages.add(msg);
    }

    return visibleMessages;
  }

  @override
  State<ConversationView> createState() => _ConversationViewState();
}

class _ConversationViewState extends State<ConversationView> {
  static const double _maxColumnWidth = 760;

  final TextEditingController _controller = TextEditingController();
  final FocusNode _composerFocus = FocusNode(
    debugLabel: 'ConversationComposer',
  );
  final FocusNode _dockFocus = FocusNode(debugLabel: 'ConversationWaitingDock');
  final ScrollController _scrollController = ScrollController();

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
    )..addListener(_onControllerChanged);
    _composerFocus.addListener(_onFocusChange);
    _controller.addListener(_onDraftChange);
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      if (widget.node.waiting != null && !_suppressWaitingDefault) {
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
      // Never steal focus or preselect the default option when a prompt arrives over an active draft.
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
    if (addedMessage && _scrollController.hasClients) {
      // In a reversed ListView, offset 0.0 is the bottom (latest message).
      if (_scrollController.offset <= 64) {
        _scrollController.animateTo(
          0,
          duration: UiTokens.of(context).fast,
          curve: UiTokens.of(context).ease,
        );
      }
    }
  }

  @override
  void dispose() {
    _conversation
      ..removeListener(_onControllerChanged)
      ..dispose();
    _composerFocus.removeListener(_onFocusChange);
    _controller.removeListener(_onDraftChange);
    _controller.dispose();
    _composerFocus.dispose();
    _dockFocus.dispose();
    _scrollController.dispose();
    super.dispose();
  }

  void _onControllerChanged() {
    if (mounted) setState(() {});
  }

  void _onFocusChange() {
    if (mounted) setState(() {});
  }

  void _onDraftChange() {
    final currentText = _controller.text;
    if (currentText != _lastDraftText) {
      _lastDraftText = currentText;
      _mentionDismissOffset = null;
      _mentionSelectedIndex = 0;
    }
    if (mounted) setState(() {});
  }

  ActiveMentionToken? _activeMentionToken() => parseActiveMentionToken(
    _controller.text,
    _controller.selection,
    dismissedOffset: _mentionDismissOffset,
  );

  List<String> _mentionCandidates(String query) =>
      resolveMentionCandidates(widget.node.messages, query);

  void _insertMention(ActiveMentionToken token, String handle) {
    final text = _controller.text;
    final replacement = '@$handle ';
    final next = text.replaceRange(token.start, token.end, replacement);
    final nextOffset = token.start + replacement.length;
    _lastDraftText = next;
    _mentionDismissOffset = null;
    _mentionSelectedIndex = 0;
    _controller.value = TextEditingValue(
      text: next,
      selection: TextSelection.collapsed(offset: nextOffset),
    );
    _composerFocus.requestFocus();
  }

  void _appendDictationDraft(String text) {
    final trimmed = text.trim();
    if (trimmed.isEmpty) return;
    final existing = _controller.text;
    final next = existing.isEmpty
        ? trimmed
        : existing.endsWith(' ') || existing.endsWith('\n')
        ? '$existing$trimmed'
        : '$existing $trimmed';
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

  // The composer's paperclip: one file from the person's device, uploaded and staged above the field.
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

  // A held mic: the clip is staged and sent at once, the way a messenger sends a voice note.
  Future<void> _sendVoiceNote(Uint8List audio, String mimeType) async {
    await _stageVoiceNoteClip(audio, mimeType);
    if (mounted && _stagedAttachments.isNotEmpty) await _submit();
  }

  Future<void> _stageVoiceNoteClip(Uint8List audio, String mimeType) async {
    final uploader = widget.ctx.uploadAttachment;
    if (uploader == null || !mounted) return;
    setState(() => _uploadingAttachment = true);
    try {
      final ext = audioExtensionForMime(mimeType);
      // Estimate WAV duration from 16 kHz 16-bit mono PCM payload when available.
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
      if (mounted) {
        setState(() => _stagedAttachments.add(uploaded));
      }
    } catch (error) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text('Could not upload voice clip: $error')),
        );
      }
    } finally {
      if (mounted) {
        setState(() => _uploadingAttachment = false);
      }
    }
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
          if (_controller.text == draft) {
            _controller.clear();
          }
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
      // A refused send keeps the draft; the host shows the refusal.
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
      if (mounted) {
        setState(() => _submitting = false);
      }
    }
  }

  void _activateStop() {
    final stop = widget.node.stop;
    if (stop == null || !stop.enabled || !widget.ctx.interactive) return;
    unawaited(pressCommand(stop.key, stop.command, widget.ctx, context));
  }

  // Sends the picker's command with the model id as its value and updates the
  // visible model pill immediately while the brain reconciles.
  Future<void> _selectModel(ModelSelectNode picker, String modelId) async {
    final trimmed = modelId.trim();
    if (!widget.ctx.interactive || trimmed.isEmpty) return;
    final previous = _optimisticModelId;
    final choice = _findModelChoice(trimmed);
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

  ModelChoice? _findModelChoice(String modelId) {
    final models = widget.models;
    if (models == null) return null;
    for (final choice in models) {
      if (choice.id == modelId) return choice;
    }
    return null;
  }

  KeyEventResult _handleConversationKey(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent) return KeyEventResult.ignored;
    if (event.logicalKey == LogicalKeyboardKey.escape) {
      final stop = widget.node.stop;
      if (stop != null && stop.enabled && widget.ctx.interactive) {
        _activateStop();
        return KeyEventResult.handled;
      }
      if (_conversation.voiceSession != null) {
        _conversation.closeVoiceMode();
        return KeyEventResult.handled;
      }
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
    final isEnter =
        key == LogicalKeyboardKey.enter ||
        key == LogicalKeyboardKey.numpadEnter;
    if (isEnter && !HardwareKeyboard.instance.isShiftPressed) {
      if (event is KeyDownEvent) {
        unawaited(_submit());
      }
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final messages = widget.node.messages;
    final error = widget.node.error;
    final empty = widget.node.empty;
    final waiting = widget.node.waiting;

    final hasTimelineEntries = messages.isNotEmpty || error != null;

    final content = ColoredBox(
      color: c.surfacePage,
      child: LayoutBuilder(
        builder: (context, box) {
          final tightHeight = box.hasBoundedHeight && box.maxHeight < 220;
          if (tightHeight) {
            return SingleChildScrollView(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                mainAxisSize: MainAxisSize.min,
                children: [
                  _buildHeader(context),
                  if (widget.huddleStrip != null) widget.huddleStrip!,
                  _buildBottomDock(context, c, waiting),
                ],
              ),
            );
          }
          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              _buildHeader(context),
              if (widget.huddleStrip != null) widget.huddleStrip!,
              Expanded(
                child: UiFadeThroughTransition(
                  contentKey: hasTimelineEntries,
                  child: hasTimelineEntries
                      ? _buildTimeline(context, messages, error)
                      : (empty != null
                            ? renderEmptyState(empty, widget.ctx.deeper())
                            : const SizedBox.shrink()),
                ),
              ),
              _buildBottomDock(context, c, waiting),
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
    return _stripConversationsPrefix(widget.conversationKey);
  }

  static String? _stripConversationsPrefix(String? raw) {
    final trimmed = raw?.trim();
    if (trimmed == null || trimmed.isEmpty) return null;
    const prefix = 'conversations/';
    final stripped = trimmed.startsWith(prefix)
        ? trimmed.substring(prefix.length).trim()
        : trimmed;
    return stripped.isEmpty ? null : stripped;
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
        // A call includes the assistant by default. The avatar's kind describes the chat
        // (assistant or person), not whether the call may hear and answer.
        includeIno: true,
        talkFallbackId: _talkConversation,
        talkConnector: widget.ctx.talk,
        createMicStream: widget.ctx.createMicStream,
        createAudioOut: widget.ctx.createAudioOut,
      );
      if (!mounted) return;
      if (result.error != null) {
        setState(() => _callPlanError = result.error);
      }
    } finally {
      if (mounted) {
        setState(() => _startingCall = false);
      }
    }
  }

  // The thread header: avatar, name and presence; an always-visible active
  // model pill for agent chats, plus voice and video call controls.
  Widget _buildHeader(BuildContext context) {
    final composer = widget.node.composer;
    final models = widget.models ?? const <ModelChoice>[];
    final talk = _talkConversation;
    final inCall = _conversation.voiceSession != null;
    final avatar = parseAvatarKind(widget.avatarKind);
    final effectiveModelId = _optimisticModelId ?? widget.activeModelId;
    final effectiveModelLabel = _optimisticModelId != null
        ? null
        : composer.activeModelLabel;
    final effectiveProviderIcon = _optimisticModelId != null
        ? null
        : composer.activeProviderIcon;

    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        LayoutBuilder(
          builder: (context, constraints) {
            final compactHeader =
                constraints.hasBoundedWidth && constraints.maxWidth < 460;
            return UiThreadHeader(
              title: _title,
              leading: threadLeading(avatar, _title),
              status: widget.presence,
              statusIcon: presenceIcon(widget.presence),
              actions: [
                if (models.isNotEmpty) ...[
                  ModelPickerButton(
                    key: const ValueKey('thread-header-model-pill'),
                    models: models,
                    activeModelId: effectiveModelId,
                    activeModelLabel: effectiveModelLabel,
                    activeProviderIcon: effectiveProviderIcon,
                    enabled: widget.ctx.interactive,
                    maxTriggerWidth: compactHeader ? 128 : 200,
                    onSelect: widget.selectModel == null
                        ? null
                        : (id) =>
                              unawaited(_selectModel(widget.selectModel!, id)),
                    onPin: widget.pinModel == null
                        ? null
                        : (id) => unawaited(_selectModel(widget.pinModel!, id)),
                    onSaveProviderKey: widget.ctx.callNeuron != null
                        ? (providerId, apiKey) async {
                            await widget.ctx.callNeuron!(
                              'ai.models',
                              'main',
                              'SaveProviderCredential',
                              [providerId, apiKey],
                            );
                          }
                        : null,
                    onOpenApiKeys: widget.ctx.onActivate != null
                        ? () => widget.ctx.onActivate!(
                            WorkspaceAppActivation.settings(
                              tab: 'keys',
                              section: 'keys',
                            ),
                          )
                        : null,
                  ),
                  const SizedBox(width: 6),
                ],
                if ((talk != null || widget.callApi != null) &&
                    widget.ctx.enabled)
                  UiIconBtn(
                    key: const ValueKey('thread-header-call'),
                    icon: inCall ? LucideIcons.phoneOff : LucideIcons.phone,
                    hint: inCall ? 'End call' : 'Call $_title',
                    onTap: _startingCall
                        ? null
                        : () => unawaited(_startCall(videoEnabled: false)),
                  ),
                if (widget.callApi != null && widget.ctx.enabled)
                  UiIconBtn(
                    key: const ValueKey('thread-header-video-call'),
                    icon: LucideIcons.video,
                    hint: 'Video call $_title',
                    onTap: _startingCall
                        ? null
                        : () => unawaited(_startCall(videoEnabled: true)),
                  ),
              ],
            );
          },
        ),
        if (_callPlanError != null)
          FriendlyErrorBanner(
            key: const ValueKey('call-plan-error-banner'),
            error: _callPlanError!,
            detailsTitle: 'Call diagnostics',
            onRetry: _startingCall
                ? null
                : () => unawaited(
                    _startCall(videoEnabled: _lastCallVideoEnabled),
                  ),
            onDismiss: () => setState(() => _callPlanError = null),
          ),
      ],
    );
  }

  String _resolveFreeSparkModelId() {
    final models = widget.models;
    if (models != null) {
      for (final choice in models) {
        final id = choice.id.toLowerCase();
        final label = choice.label.toLowerCase();
        if (id.contains('spark') || label.contains('free spark')) {
          return choice.id;
        }
      }
    }
    return 'intochat/spark-free';
  }

  Future<void> _switchToFreeSpark() async {
    final picker = widget.selectModel;
    if (picker == null) return;
    await _selectModel(picker, _resolveFreeSparkModelId());
  }

  static String _resolveReceiptSkillId(
    MessageNode message,
    UiGiTurnReceipt receipt,
  ) {
    final head = receipt.activeVennHeadId?.trim();
    if (head != null && head.isNotEmpty) return head;
    final route = receipt.selectedRoute.trim();
    if (route.isNotEmpty && route != 'none') return route;
    return message.id;
  }

  Future<void> _handleInhibitAndRetry(
    MessageNode message,
    UiGiTurnReceipt receipt,
  ) async {
    if (widget.onInhibitAndRetry != null) {
      await widget.onInhibitAndRetry!(message, receipt);
      return;
    }
    final skillId = _resolveReceiptSkillId(message, receipt);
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
    final skillId = _resolveReceiptSkillId(message, receipt);
    widget.ctx.onActivate?.call(
      WorkspaceAppActivation(
        application: 'creator',
        operation: 'open',
        input: 'export-skill:$skillId',
      ),
    );
  }

  Widget _buildTimeline(
    BuildContext context,
    List<MessageNode> messages,
    ErrorLineNode? error,
  ) {
    final visibleMessages = ConversationView.deduplicateTimelineMessages(
      messages,
      seenAt: _messageFirstSeenAt,
    );
    final hasError = error != null;
    final itemCount = visibleMessages.length + (hasError ? 1 : 0);
    final modelNames = _buildModelNames(widget.models);

    return ListView.builder(
      controller: _scrollController,
      reverse: true,
      padding: const EdgeInsets.fromLTRB(24, 24, 24, 16),
      itemCount: itemCount,
      itemBuilder: (context, reversedIndex) {
        if (hasError && reversedIndex == 0) {
          final isStall = ConversationView.isStallOrTimeoutError(error);
          return Padding(
            padding: const EdgeInsets.only(top: 12),
            child: Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: _maxColumnWidth),
                child: Align(
                  alignment: Alignment.centerLeft,
                  child: isStall
                      ? _StallRecoveryCard(
                          key: const ValueKey('timeline-stall-recovery-card'),
                          error: error,
                          onSwitchToSpark: widget.selectModel != null
                              ? () => unawaited(_switchToFreeSpark())
                              : null,
                          onRetry:
                              widget.onErrorAction ??
                              ((error.action != null &&
                                      error.action!.enabled &&
                                      widget.ctx.interactive)
                                  ? () => unawaited(
                                      pressCommand(
                                        error.action!.key,
                                        error.action!.command,
                                        widget.ctx,
                                        context,
                                      ),
                                    )
                                  : null),
                        )
                      : ErrorLineView(
                          node: error,
                          ctx: widget.ctx.deeper(),
                          onAction: widget.onErrorAction,
                        ),
                ),
              ),
            ),
          );
        }

        final msgOffset = hasError ? reversedIndex - 1 : reversedIndex;
        final messageIndex = visibleMessages.length - 1 - msgOffset;
        final msg = visibleMessages[messageIndex];
        final pendingText = _conversation.pendingTextFor(msg);
        final sender = msg.sender;
        final isSelf = sender != null
            ? sender.kind == SenderKind.self
            : parseMessageRole(msg.role) == WireMessageRole.user;
        final isOtherHuman = sender != null && sender.kind == SenderKind.human;
        return Padding(
          key: ValueKey('msg:${msg.id}'),
          padding: const EdgeInsets.symmetric(vertical: 8),
          child: Center(
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: _maxColumnWidth),
              child: isSelf
                  ? _UserMessageItem(message: msg, ctx: widget.ctx.deeper())
                  : isOtherHuman
                  ? _OtherHumanMessageItem(
                      message: msg,
                      sender: sender,
                      ctx: widget.ctx.deeper(),
                    )
                  : _AssistantMessageItem(
                      message: msg,
                      ctx: widget.ctx.deeper(),
                      modelNames: modelNames,
                      textOverride: pendingText,
                      readAloud: widget.readAloud,
                      reading: _conversation.readingMessageId == msg.id,
                      onReadAloud: (text) => unawaited(
                        _conversation.toggleReadAloud(msg.id, text),
                      ),
                      giReceipt: widget.giReceipts?[msg.id],
                      onSwitchToSpark: widget.selectModel != null
                          ? () => unawaited(_switchToFreeSpark())
                          : null,
                      onInhibitAndRetry: widget.giReceipts?[msg.id] != null
                          ? () => unawaited(
                              _handleInhibitAndRetry(
                                msg,
                                widget.giReceipts![msg.id]!,
                              ),
                            )
                          : null,
                      onExportSkill: widget.giReceipts?[msg.id] != null
                          ? () => _handleExportSkill(
                              msg,
                              widget.giReceipts![msg.id]!,
                            )
                          : null,
                    ),
            ),
          ),
        );
      },
    );
  }

  static Map<String, String> _buildModelNames(List<ModelChoice>? choices) {
    if (choices == null || choices.isEmpty) return const <String, String>{};
    final names = <String, String>{};
    for (final choice in choices) {
      names[choice.id] = choice.label;
      final parsed = parseDeviceModelId(choice.id);
      if (parsed != null) {
        names.putIfAbsent(parsed.modelId, () => choice.label);
      }
    }
    return names;
  }

  Widget _buildBottomDock(BuildContext context, UiColors c, Node? waiting) {
    if (widget.dockedPrompt != null) {
      return Container(
        padding: const EdgeInsets.fromLTRB(24, 10, 24, 16),
        decoration: BoxDecoration(
          color: c.surfacePage,
          border: Border(top: BorderSide(color: c.borderHairline, width: 0.5)),
        ),
        child: Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: _maxColumnWidth),
            child: widget.dockedPrompt!,
          ),
        ),
      );
    }
    final stop = widget.node.stop;
    final composer = widget.node.composer;
    final focused = _composerFocus.hasFocus;
    final canSend =
        _composerEnabled &&
        (_controller.text.trim().isNotEmpty || _stagedAttachments.isNotEmpty);
    // Calling and the model live in the header; the composer keeps attach, text and mic.
    final canHoldVoiceNote = widget.ctx.uploadAttachment != null;

    return Container(
      padding: const EdgeInsets.fromLTRB(24, 10, 24, 16),
      decoration: BoxDecoration(
        color: c.surfacePage,
        border: Border(top: BorderSide(color: c.borderHairline, width: 0.5)),
      ),
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: _maxColumnWidth),
          child: UiFadeThroughTransition(
            contentKey: waiting != null && !_chattingAboutWaiting,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (waiting != null && !_chattingAboutWaiting)
                  ConstrainedBox(
                    constraints: const BoxConstraints(maxHeight: 380),
                    child: SingleChildScrollView(
                      child: Semantics(
                        liveRegion: true,
                        label: 'Waiting for your response',
                        child: PromptScope(
                          docked: true,
                          suppressDefault: _suppressWaitingDefault,
                          onChat: () {
                            setState(() => _chattingAboutWaiting = true);
                            WidgetsBinding.instance.addPostFrameCallback((_) {
                              if (mounted) {
                                _composerFocus.requestFocus();
                              }
                            });
                          },
                          child: PromptKeys(
                            focusNode: _dockFocus,
                            autofocus: !_suppressWaitingDefault,
                            defaultSelection: !_suppressWaitingDefault,
                            child: NodeRenderer.render(
                              waiting,
                              widget.ctx.deeper(),
                            ),
                          ),
                        ),
                      ),
                    ),
                  )
                else
                  Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      if (waiting != null && _chattingAboutWaiting)
                        Padding(
                          padding: const EdgeInsets.only(bottom: 8),
                          child: Container(
                            padding: const EdgeInsets.symmetric(
                              horizontal: 12,
                              vertical: 8,
                            ),
                            decoration: BoxDecoration(
                              color: c.accentTint,
                              borderRadius: BorderRadius.circular(10),
                              border: Border.all(color: c.borderHairline),
                            ),
                            child: Row(
                              children: [
                                Icon(
                                  LucideIcons.hand,
                                  size: 14,
                                  color: c.accent,
                                ),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: Text(
                                    'Choice waiting — chat about this without losing your pending choice',
                                    style: UiType.textStyle(
                                      12,
                                      weight: FontWeight.w500,
                                      color: c.textStrong,
                                    ),
                                  ),
                                ),
                                UiMixButton.preset(
                                  key: const ValueKey('return-to-choice'),
                                  label: 'Return to choice',
                                  style: UiMixButtonStyle.link,
                                  compact: true,
                                  onPressed: () {
                                    setState(
                                      () => _chattingAboutWaiting = false,
                                    );
                                    WidgetsBinding.instance
                                        .addPostFrameCallback((_) {
                                          if (mounted) {
                                            PromptKeys.focus(_dockFocus);
                                          }
                                        });
                                  },
                                ),
                              ],
                            ),
                          ),
                        ),
                      if (stop != null)
                        _StopHintBar(
                          label: stop.label,
                          enabled: stop.enabled && widget.ctx.interactive,
                          onTap: _activateStop,
                        ),
                      if (composer.activeContextLabel case final ctxLabel?
                          when ctxLabel.trim().isNotEmpty)
                        Padding(
                          padding: const EdgeInsets.only(bottom: 8),
                          child: Align(
                            alignment: Alignment.centerLeft,
                            child: _ActiveContextChip(
                              label: ctxLabel.trim(),
                              onClear:
                                  widget.ctx.interactive &&
                                      composer.onClearContext != null
                                  ? () => pressCommand(
                                      'composer-clear-context',
                                      composer.onClearContext,
                                      widget.ctx,
                                      null,
                                    )
                                  : null,
                            ),
                          ),
                        ),
                      if (_activeMentionToken() case final mentionToken?)
                        if (_mentionCandidates(mentionToken.query)
                            case final candidates when candidates.isNotEmpty)
                          Padding(
                            padding: const EdgeInsets.only(bottom: 8),
                            child: Wrap(
                              key: const ValueKey('composer-mention-pills'),
                              spacing: 6,
                              runSpacing: 6,
                              children: [
                                for (var i = 0; i < candidates.length; i++)
                                  UiMixButton.preset(
                                    key: ValueKey(
                                      'composer-mention-${candidates[i]}',
                                    ),
                                    label: '@${candidates[i]}',
                                    style:
                                        i ==
                                            _mentionSelectedIndex.clamp(
                                              0,
                                              candidates.length - 1,
                                            )
                                        ? UiMixButtonStyle.primary
                                        : UiMixButtonStyle.secondary,
                                    compact: true,
                                    onPressed: () => _insertMention(
                                      mentionToken,
                                      candidates[i],
                                    ),
                                  ),
                              ],
                            ),
                          ),
                      if (_stagedAttachments.isNotEmpty)
                        Padding(
                          padding: const EdgeInsets.only(bottom: 8),
                          child: Wrap(
                            spacing: 8,
                            runSpacing: 6,
                            children: [
                              for (
                                var i = 0;
                                i < _stagedAttachments.length;
                                i++
                              )
                                _StagedAttachmentChip(
                                  attachment: _stagedAttachments[i],
                                  onRemove: () => setState(
                                    () => _stagedAttachments.removeAt(i),
                                  ),
                                ),
                            ],
                          ),
                        ),
                      UiComposerFrame(
                        focused: focused,
                        padding: const EdgeInsets.fromLTRB(14, 8, 8, 8),
                        child: Row(
                          crossAxisAlignment: CrossAxisAlignment.end,
                          children: [
                            if (canHoldVoiceNote) ...[
                              UiMixIconButton(
                                key: const ValueKey('composer-attach'),
                                tooltip: 'Attach a file',
                                size: 38,
                                iconSize: 18,
                                icon: LucideIcons.paperclip,
                                onPressed:
                                    _composerEnabled && !_uploadingAttachment
                                    ? () => unawaited(_pickAttachment())
                                    : null,
                              ),
                              const SizedBox(width: 4),
                            ],
                            Expanded(
                              child: Focus(
                                onKeyEvent: _handleComposerKey,
                                child: TextField(
                                  controller: _controller,
                                  focusNode: _composerFocus,
                                  enabled:
                                      composer.enabled &&
                                      widget.ctx.interactive,
                                  minLines: 1,
                                  maxLines: 6,
                                  keyboardType: TextInputType.multiline,
                                  textInputAction: TextInputAction.newline,
                                  style: UiType.textStyle(
                                    14,
                                    color: c.textStrong,
                                    height: 1.45,
                                  ),
                                  decoration: InputDecoration(
                                    isDense: true,
                                    filled: false,
                                    border: InputBorder.none,
                                    enabledBorder: InputBorder.none,
                                    focusedBorder: InputBorder.none,
                                    disabledBorder: InputBorder.none,
                                    contentPadding: const EdgeInsets.symmetric(
                                      vertical: 9,
                                    ),
                                    hintText: composer.placeholder,
                                    hintStyle: UiType.textStyle(
                                      14,
                                      color: c.textSubtle,
                                      height: 1.45,
                                    ),
                                  ),
                                ),
                              ),
                            ),
                            if (composer.dictation) ...[
                              const SizedBox(width: 8),
                              UiVoiceInput(
                                enabled: _composerEnabled,
                                onTranscribe: widget.ctx.transcribe,
                                onDraft: _appendDictationDraft,
                              ),
                            ],
                            const SizedBox(width: 8),
                            // Messenger composer: the mic stands where Send will be until there is
                            // something to send; holding it records and sends a voice note.
                            if (canHoldVoiceNote && !canSend && !_submitting)
                              UiVoiceInput(
                                key: const ValueKey('composer-voice-note'),
                                enabled: _composerEnabled,
                                holdToRecord: true,
                                label: 'Hold to record a voice note',
                                onAudio: _sendVoiceNote,
                              )
                            else
                              _SendIconButton(
                                key: const ValueKey('composer-send'),
                                enabled: canSend,
                                busy: _submitting,
                                onTap: _submit,
                              ),
                          ],
                        ),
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

class _UserMessageItem extends StatelessWidget {
  const _UserMessageItem({required this.message, required this.ctx});

  final MessageNode message;
  final NodeContext ctx;

  @override
  Widget build(BuildContext context) {
    final sending =
        parseMessageStatus(message.status) == WireMessageStatus.sending;
    final cards = message.cards ?? const <Node>[];
    final attachments = message.attachments ?? const <AttachmentNode>[];

    return Align(
      alignment: Alignment.centerRight,
      child: Opacity(
        opacity: sending ? 0.6 : 1.0,
        child: LayoutBuilder(
          builder: (context, box) => ConstrainedBox(
            constraints: BoxConstraints(
              maxWidth: box.maxWidth.isFinite ? box.maxWidth * 0.78 : 520,
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.end,
              children: [
                if (attachments.isNotEmpty) ...[
                  for (var i = 0; i < attachments.length; i++) ...[
                    if (i > 0) const SizedBox(height: 8),
                    parseAttachmentKind(attachments[i].kind) ==
                            WireAttachmentKind.voiceNote
                        ? VoiceClipCard(
                            attachment: attachments[i],
                            ctx: ctx,
                            isUserBubble: true,
                          )
                        : AttachmentPreviewCard(
                            attachment: attachments[i],
                            ctx: ctx,
                          ),
                  ],
                  if (message.text.isNotEmpty) const SizedBox(height: 8),
                ],
                if (message.text.isNotEmpty)
                  if (Theme.of(context).brightness == Brightness.dark)
                    Container(
                      key: ValueKey('msg-user-bubble:${message.id}'),
                      padding: const EdgeInsets.symmetric(
                        horizontal: 14,
                        vertical: 10,
                      ),
                      decoration: BoxDecoration(
                        color: const Color(0xFF2A2A2C),
                        borderRadius: BorderRadius.circular(18),
                      ),
                      child: Text(
                        message.text,
                        style: const TextStyle(
                          color: Color(0xFFFFFFFF),
                          fontSize: 17,
                          fontFamily: 'SF Pro Text',
                          height: 1.47,
                        ),
                      ),
                    )
                  else
                    UiUserBubble(
                      key: ValueKey('msg-user-bubble:${message.id}'),
                      child: Text(message.text),
                    ),
                if (cards.isNotEmpty) ...[
                  if (message.text.isNotEmpty) const SizedBox(height: 8),
                  for (var i = 0; i < cards.length; i++) ...[
                    if (i > 0) const SizedBox(height: 8),
                    NodeRenderer.render(cards[i], ctx),
                  ],
                ],
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _OtherHumanMessageItem extends StatelessWidget {
  const _OtherHumanMessageItem({
    required this.message,
    required this.sender,
    required this.ctx,
  });

  final MessageNode message;
  final SenderIdentity sender;
  final NodeContext ctx;

  @override
  Widget build(BuildContext context) {
    final displayName = sender.displayName.trim().isNotEmpty
        ? sender.displayName.trim()
        : sender.accountId;
    final cards = message.cards ?? const <Node>[];

    return Align(
      key: ValueKey('msg-human:${message.id}'),
      alignment: Alignment.centerLeft,
      child: UiPeerMessageBubble(
        senderName: displayName,
        avatarKey: ValueKey('msg-avatar:${message.id}'),
        speakerKey: ValueKey('msg-speaker:${message.id}'),
        body: message.text.isNotEmpty ? Text(message.text) : null,
        bubbleWrapper: message.text.isNotEmpty
            ? (bubble) => UiCopyableMessage(
                copyText: (_) => message.text,
                child: bubble,
              )
            : null,
        below: [for (final card in cards) NodeRenderer.render(card, ctx)],
      ),
    );
  }
}

class _AssistantMessageItem extends StatelessWidget {
  const _AssistantMessageItem({
    required this.message,
    required this.ctx,
    this.modelNames = const <String, String>{},
    this.textOverride,
    this.readAloud = false,
    this.reading = false,
    this.onReadAloud,
    this.giReceipt,
    this.onSwitchToSpark,
    this.onInhibitAndRetry,
    this.onExportSkill,
  });

  final MessageNode message;
  final NodeContext ctx;
  final Map<String, String> modelNames;
  final String? textOverride;
  final bool readAloud;
  final bool reading;
  final ValueChanged<String>? onReadAloud;
  final UiGiTurnReceipt? giReceipt;
  final VoidCallback? onSwitchToSpark;
  final VoidCallback? onInhibitAndRetry;
  final VoidCallback? onExportSkill;

  // The provider's mark before the model's name, when the wire names a known one.
  static Widget? _modelIcon(String? providerIcon, String? label) {
    final spec = BrandVisuals.tryForIconKey(providerIcon, label: label);
    return spec == null ? null : IcBrandIcon(spec: spec, size: 13);
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final text = textOverride ?? message.text;
    final activities = message.activities ?? const <ActivityNode>[];
    final cards = message.cards ?? const <Node>[];
    final attachments = message.attachments ?? const <AttachmentNode>[];
    final isRunning =
        parseMessageStatus(message.status) == WireMessageStatus.running;
    final model = message.model;
    final explicitModelLabel = message.modelLabel;
    final rawChipModel =
        (explicitModelLabel != null && explicitModelLabel.trim().isNotEmpty)
        ? explicitModelLabel
        : model;
    final formattedChipLabel = rawChipModel != null
        ? modelLabel(rawChipModel, modelNames)
        : null;
    final retry = message.retry;
    final regenerate = retry != null && isRegenerateRetryKey(retry.key)
        ? retry
        : null;
    final failedRetry = regenerate == null ? retry : null;
    final sender = message.sender;
    final showRoomAgentBadge =
        sender != null && sender.kind == SenderKind.agent && sender.roomScoped;
    final agentBadgeLabel =
        sender != null && sender.displayName.trim().isNotEmpty
        ? sender.displayName.trim()
        : '@Ino · Room only';

    final modelName = displayModelName(formattedChipLabel);
    final copyText = text.trim();
    return Align(
      alignment: Alignment.centerLeft,
      child: UiAssistantMessage(
        keepActionsVisible: reading,
        model: modelName,
        modelKey: ValueKey('msg-model:${message.id}'),
        modelIcon: _modelIcon(message.providerIcon, formattedChipLabel),
        giReceipt: giReceipt,
        actions: [
          if (copyText.isNotEmpty && !isRunning)
            UiMessageAction(
              key: const Key('ui_copy_message'),
              icon: LucideIcons.copy,
              hint: 'Copy',
              onTap: () =>
                  unawaited(Clipboard.setData(ClipboardData(text: copyText))),
            ),
          if (regenerate != null && regenerate.enabled && ctx.interactive)
            UiMessageAction(
              key: ValueKey(regenerate.key),
              icon: LucideIcons.refreshCw,
              hint: regenerate.label,
              onTap: () => unawaited(
                pressCommand(regenerate.key, regenerate.command, ctx, context),
              ),
            ),
          if (readAloud &&
              ctx.speak != null &&
              !isRunning &&
              copyText.isNotEmpty)
            UiMessageAction(
              key: ValueKey('message-read-aloud:${message.id}'),
              icon: reading ? LucideIcons.square : LucideIcons.volume2,
              hint: reading ? 'Stop reading' : 'Read aloud',
              onTap: () => onReadAloud?.call(text),
            ),
        ],
        above: [
          if (showRoomAgentBadge)
            UiTag(
              agentBadgeLabel,
              key: ValueKey('msg-agent-badge:${message.id}'),
              tone: UiNodeTone.accent,
              icon: LucideIcons.sparkles,
            ),
          if (activities.isNotEmpty)
            _ToolsSummary(
              key: ValueKey('msg-tools:${message.id}'),
              activities: activities,
            ),
        ],
        body: Column(
          key: ValueKey('msg-text:${message.id}'),
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            if (text.isNotEmpty) UiAssistantMarkdown(text),
            if (isRunning) ...[
              if (text.isNotEmpty) const SizedBox(height: 6),
              Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  UiLottie(
                    asset: 'assets/lottie/ino_thinking.json',
                    width: 20,
                    height: 20,
                    fallbackIcon: 'sparkles',
                    fallbackColor: c.working,
                  ),
                  const SizedBox(width: 6),
                  Text(
                    'Ino is thinking…',
                    style: UiType.textStyle(12.5, color: c.textMuted),
                  ),
                ],
              ),
            ],
          ],
        ),
        below: [
          for (final a in attachments)
            parseAttachmentKind(a.kind) == WireAttachmentKind.voiceNote
                ? VoiceClipCard(attachment: a, ctx: ctx)
                : AttachmentPreviewCard(attachment: a, ctx: ctx),
          for (final card in cards) NodeRenderer.render(card, ctx),
          if (giReceipt != null && !isRunning)
            _GiReceiptInlineActions(
              messageId: message.id,
              receipt: giReceipt!,
              onInhibitAndRetry: onInhibitAndRetry,
              onExportSkill: onExportSkill,
            ),
          if (message.error case final error?)
            if (ConversationView.isStallOrTimeoutError(error))
              _StallRecoveryCard(
                key: ValueKey('msg-stall-recovery:${message.id}'),
                error: error,
                onSwitchToSpark: onSwitchToSpark,
                onRetry: failedRetry != null &&
                        failedRetry.enabled &&
                        ctx.interactive
                    ? () => unawaited(
                        pressCommand(
                          failedRetry.key,
                          failedRetry.command,
                          ctx,
                          context,
                        ),
                      )
                    : null,
              )
            else
              // Why the reply failed; the retry below asks for this turn again.
              ErrorLineView(
                key: ValueKey('msg-error:${message.id}'),
                node: ErrorLineNode(
                  what: error.what,
                  detail: error.detail,
                  action: null,
                ),
                ctx: ctx,
              ),
          if (failedRetry != null &&
              (message.error == null ||
                  !ConversationView.isStallOrTimeoutError(message.error!)))
            keyedControl(
              failedRetry.key,
              UiMixButton.preset(
                label: failedRetry.label,
                style: UiMixButtonStyle.secondary,
                iconData: LucideIcons.rotateCcw,
                compact: true,
                onPressed: failedRetry.enabled && ctx.interactive
                    ? () => pressCommand(
                        failedRetry.key,
                        failedRetry.command,
                        ctx,
                        context,
                      )
                    : null,
              ),
            ),
        ],
      ),
    );
  }
}

/// A reply's tool calls folded to one "Used N tools" line; a tap lists them.
/// While a tool still runs, the line shows it running.
class _ToolsSummary extends StatefulWidget {
  const _ToolsSummary({super.key, required this.activities});

  final List<ActivityNode> activities;

  @override
  State<_ToolsSummary> createState() => _ToolsSummaryState();
}

class _ToolsSummaryState extends State<_ToolsSummary> {
  bool _open = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final activities = widget.activities;
    final running = activities.any(
      (a) => parseActivityStatus(a.status) == WireActivityStatus.running,
    );
    final failed = activities.any(
      (a) => parseActivityStatus(a.status) == WireActivityStatus.failed,
    );
    final count = activities.length;
    final label = running
        ? 'Using ${count == 1 ? '1 tool' : '$count tools'}…'
        : 'Used ${count == 1 ? '1 tool' : '$count tools'}';
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Semantics(
          button: true,
          expanded: _open,
          label: label,
          child: InkWell(
            key: const ValueKey('msg-tools-toggle'),
            borderRadius: BorderRadius.circular(8),
            onTap: () => setState(() => _open = !_open),
            child: Container(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(8),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  if (running)
                    WorkingSpinner(size: 11, color: c.working)
                  else
                    Icon(
                      failed ? LucideIcons.circleAlert : LucideIcons.wrench,
                      size: 12,
                      color: failed ? c.error : c.textMuted,
                    ),
                  const SizedBox(width: 6),
                  Text(
                    label,
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w500,
                      color: c.textBody,
                    ),
                  ),
                  const SizedBox(width: 4),
                  Icon(
                    _open ? LucideIcons.chevronDown : LucideIcons.chevronRight,
                    size: 12,
                    color: c.textSubtle,
                  ),
                ],
              ),
            ),
          ),
        ),
        if (_open || running) ...[
          const SizedBox(height: 6),
          Wrap(
            spacing: 6,
            runSpacing: 6,
            children: [
              for (final act in activities)
                if (_open ||
                    parseActivityStatus(act.status) ==
                        WireActivityStatus.running)
                  _ActivityPill(activity: act),
            ],
          ),
        ],
      ],
    );
  }
}

class _ActivityPill extends StatelessWidget {
  const _ActivityPill({required this.activity});

  final ActivityNode activity;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final status = parseActivityStatus(activity.status);
    final running = status == WireActivityStatus.running;
    final failed = status == WireActivityStatus.failed;
    final fg = failed ? c.error : (running ? c.working : c.textMuted);
    final bg = failed ? c.errorBg : (running ? c.workingBg : c.surfaceSunk);
    final brandSpec = BrandVisuals.tryForIconKey(
      activity.icon,
      label: activity.title,
    );
    final primaryLabel = activity.title.trim();
    final rawDetail = activity.detail?.trim();
    final secondaryDetail = (rawDetail != null && rawDetail.isNotEmpty)
        ? rawDetail
        : null;

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 4),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
        border: Border.all(
          color: (brandSpec != null && !failed && !running)
              ? (brandSpec.accent ?? c.accent).withValues(alpha: 0.28)
              : fg.withValues(alpha: 0.22),
        ),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (brandSpec != null) ...[
            IcBrandIcon(spec: brandSpec, size: 14),
            const SizedBox(width: 6),
          ],
          if (running) ...[
            WorkingSpinner(size: 11, color: fg),
            const SizedBox(width: 5),
          ] else if (failed) ...[
            Icon(LucideIcons.circleAlert, size: 12, color: fg),
            const SizedBox(width: 5),
          ] else if (brandSpec == null) ...[
            Icon(LucideIcons.check, size: 12, color: fg),
            const SizedBox(width: 6),
          ],
          Flexible(
            child: Text(
              primaryLabel,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                12,
                weight: brandSpec != null ? FontWeight.w600 : FontWeight.w500,
                color: (brandSpec != null && !failed) ? c.textStrong : fg,
              ),
            ),
          ),
          if (secondaryDetail != null && secondaryDetail.isNotEmpty) ...[
            const SizedBox(width: 5),
            Flexible(
              child: Text(
                '· $secondaryDetail',
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(12, weight: FontWeight.w500, color: fg),
              ),
            ),
          ],
          if (brandSpec != null && !running && !failed) ...[
            const SizedBox(width: 5),
            Icon(LucideIcons.check, size: 11, color: fg),
          ],
        ],
      ),
    );
  }
}

class _StagedAttachmentChip extends StatelessWidget {
  const _StagedAttachmentChip({
    required this.attachment,
    required this.onRemove,
  });

  final AttachmentNode attachment;
  final VoidCallback onRemove;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final t = UiTokens.of(context);
    final kind = parseAttachmentKind(attachment.kind);
    final isVoice = kind == WireAttachmentKind.voiceNote;
    final isImage = kind == WireAttachmentKind.image;
    return Container(
      key: ValueKey('staged-attachment:${attachment.id}'),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(t.button),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(
            isVoice
                ? LucideIcons.audioLines
                : (isImage ? LucideIcons.image : LucideIcons.paperclip),
            size: 14,
            color: c.accent,
          ),
          const SizedBox(width: 6),
          ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 180),
            child: Text(
              isVoice ? 'Voice note' : attachment.fileName,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                12.5,
                weight: FontWeight.w500,
                color: c.textStrong,
              ),
            ),
          ),
          const SizedBox(width: 6),
          GestureDetector(
            onTap: onRemove,
            child: Icon(LucideIcons.x, size: 13, color: c.textMuted),
          ),
        ],
      ),
    );
  }
}

class _StopHintBar extends StatelessWidget {
  const _StopHintBar({
    required this.label,
    required this.enabled,
    required this.onTap,
  });

  final String label;
  final bool enabled;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: MouseRegion(
        cursor: enabled ? SystemMouseCursors.click : MouseCursor.defer,
        child: GestureDetector(
          onTap: enabled ? onTap : null,
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
            decoration: BoxDecoration(
              color: c.surfaceCard,
              borderRadius: BorderRadius.circular(UiTokens.of(context).button),
              border: Border.all(color: c.borderHairline),
            ),
            child: Row(
              children: [
                WorkingSpinner(size: 13, color: c.textBody),
                const SizedBox(width: 10),
                Expanded(
                  child: Text(
                    label.isEmpty ? 'Working…' : label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      13,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ),
                const SizedBox(width: 10),
                Text(
                  'Esc to stop',
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w600,
                    color: c.textMuted,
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

class _SendIconButton extends StatelessWidget {
  const _SendIconButton({
    super.key,
    required this.enabled,
    required this.busy,
    required this.onTap,
  });

  final bool enabled;
  final bool busy;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    // Its own node: without one, the button role, label and disabled state merge
    // into the enclosing node and mark the whole thread a disabled button.
    return Semantics(
      container: true,
      button: true,
      enabled: enabled,
      label: 'Send message',
      child: MouseRegion(
        cursor: enabled ? SystemMouseCursors.click : MouseCursor.defer,
        child: GestureDetector(
          onTap: enabled ? onTap : null,
          child: AnimatedContainer(
            duration: UiMotion.effectiveDuration(
              context,
              UiTokens.of(context).fast,
            ),
            width: 38,
            height: 38,
            decoration: BoxDecoration(
              color: enabled ? c.accent : c.surfaceSunk,
              borderRadius: BorderRadius.circular(UiTokens.of(context).button),
            ),
            child: Center(
              child: busy
                  ? WorkingSpinner(size: 16, color: c.onAccent)
                  : Icon(
                      LucideIcons.arrowUp,
                      size: 18,
                      color: enabled ? c.onAccent : c.textSubtle,
                    ),
            ),
          ),
        ),
      ),
    );
  }
}

class _ActiveContextChip extends StatelessWidget {
  const _ActiveContextChip({required this.label, this.onClear});

  final String label;
  final VoidCallback? onClear;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      key: const ValueKey('composer-active-context-chip'),
      height: 28,
      padding: const EdgeInsets.only(left: 10, right: 6),
      decoration: BoxDecoration(
        color: c.accentTint,
        borderRadius: BorderRadius.circular(tokens.sm),
        border: Border.all(color: c.accent.withValues(alpha: 0.40)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Flexible(
            child: Text(
              'Editing: $label',
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                12,
                weight: FontWeight.w600,
                color: c.accent,
              ),
            ),
          ),
          if (onClear != null) ...[
            const SizedBox(width: 6),
            Semantics(
              button: true,
              label: 'Clear active editing context',
              child: MouseRegion(
                cursor: SystemMouseCursors.click,
                child: GestureDetector(
                  key: const ValueKey('composer-clear-context'),
                  behavior: HitTestBehavior.opaque,
                  onTap: onClear,
                  child: Padding(
                    padding: const EdgeInsets.all(2),
                    child: Icon(LucideIcons.x, size: 14, color: c.accent),
                  ),
                ),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

/// P4.1 Apple-minimalist dark utility card (`#2a2a2c`, `18px` radius) shown
/// when a local model stalls or times out, offering 1-click failover to Free
/// Spark (`#0066cc`), Retry, and a collapsed Details disclosure.
class _StallRecoveryCard extends StatefulWidget {
  const _StallRecoveryCard({
    super.key,
    required this.error,
    this.onSwitchToSpark,
    this.onRetry,
  });

  final ErrorLineNode error;
  final VoidCallback? onSwitchToSpark;
  final VoidCallback? onRetry;

  @override
  State<_StallRecoveryCard> createState() => _StallRecoveryCardState();
}

class _StallRecoveryCardState extends State<_StallRecoveryCard> {
  static const Color _cardBg = Color(0xFF2A2A2C);
  static const Color _sparkBlue = Color(0xFF0066CC);
  static const Color _cardBorder = Color(0x26FFFFFF);
  static const Color _secondaryBg = Color(0x1AFFFFFF);
  static const Color _titleInk = Color(0xFFF5F5F7);
  static const Color _mutedInk = Color(0xFFA1A1A6);

  bool _detailsOpen = false;

  @override
  Widget build(BuildContext context) {
    final detailText = [
      if (widget.error.what.trim().isNotEmpty) widget.error.what.trim(),
      if (widget.error.detail != null && widget.error.detail!.trim().isNotEmpty)
        widget.error.detail!.trim(),
    ].join('\n');

    return Container(
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: _cardBg,
        borderRadius: BorderRadius.circular(18),
        border: Border.all(color: _cardBorder),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          Row(
            children: [
              const Icon(
                LucideIcons.clockAlert,
                size: 16,
                color: _mutedInk,
              ),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  'Local model took too long',
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: _titleInk,
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(height: 12),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              if (widget.onSwitchToSpark != null)
                Semantics(
                  button: true,
                  label: 'Switch to Free Spark',
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: GestureDetector(
                      key: const ValueKey('stall-switch-to-spark'),
                      onTap: widget.onSwitchToSpark,
                      child: Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 14,
                          vertical: 8,
                        ),
                        decoration: BoxDecoration(
                          color: _sparkBlue,
                          borderRadius: BorderRadius.circular(980),
                        ),
                        child: Text(
                          'Switch to Free Spark',
                          style: UiType.textStyle(
                            12.5,
                            weight: FontWeight.w600,
                            color: Colors.white,
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              if (widget.onRetry != null)
                Semantics(
                  button: true,
                  label: 'Retry',
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: GestureDetector(
                      key: const ValueKey('stall-retry'),
                      onTap: widget.onRetry,
                      child: Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 14,
                          vertical: 8,
                        ),
                        decoration: BoxDecoration(
                          color: _secondaryBg,
                          borderRadius: BorderRadius.circular(980),
                        ),
                        child: Text(
                          'Retry',
                          style: UiType.textStyle(
                            12.5,
                            weight: FontWeight.w500,
                            color: _titleInk,
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              if (detailText.isNotEmpty)
                Semantics(
                  button: true,
                  expanded: _detailsOpen,
                  label: 'Details',
                  child: MouseRegion(
                    cursor: SystemMouseCursors.click,
                    child: GestureDetector(
                      key: const ValueKey('stall-details-toggle'),
                      onTap: () => setState(() => _detailsOpen = !_detailsOpen),
                      child: Padding(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 6,
                          vertical: 6,
                        ),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Text(
                              'Details',
                              style: UiType.textStyle(
                                12,
                                weight: FontWeight.w500,
                                color: _mutedInk,
                              ),
                            ),
                            const SizedBox(width: 4),
                            Icon(
                              _detailsOpen
                                  ? LucideIcons.chevronUp
                                  : LucideIcons.chevronDown,
                              size: 13,
                              color: _mutedInk,
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
                ),
            ],
          ),
          if (_detailsOpen && detailText.isNotEmpty) ...[
            const SizedBox(height: 10),
            Container(
              key: const ValueKey('stall-details-body'),
              width: double.infinity,
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(
                color: const Color(0xFF1D1D1F),
                borderRadius: BorderRadius.circular(10),
                border: Border.all(color: _cardBorder),
              ),
              child: SelectableText(
                detailText,
                style: UiType.tabularStyle(11.5, color: _mutedInk),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

/// P4.4 Quiet inline actions on a compounded GI reply (`Learned · 0 tokens`):
/// - "Do it differently" (`#2997ff`) -> 1-turn `-1.0f` inhibition + LLM re-run
/// - "Export skill" (`#2997ff`) -> 1-click open `CreatorApp` pre-filled with
///   the crystallized `.intochatskill` bundle
class _GiReceiptInlineActions extends StatelessWidget {
  const _GiReceiptInlineActions({
    required this.messageId,
    required this.receipt,
    this.onInhibitAndRetry,
    this.onExportSkill,
  });

  static const Color _appleLinkBlue = Color(0xFF2997FF);

  final String messageId;
  final UiGiTurnReceipt receipt;
  final VoidCallback? onInhibitAndRetry;
  final VoidCallback? onExportSkill;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final summaryLabel = receipt.usedSystemOneFastPath
        ? 'Learned · 0 tokens'
        : 'Learned · ${receipt.estimatedTokensOffloaded} tokens offloaded';

    return Wrap(
      key: ValueKey('gi-receipt-actions:$messageId'),
      spacing: 12,
      runSpacing: 6,
      crossAxisAlignment: WrapCrossAlignment.center,
      children: [
        Text(
          summaryLabel,
          style: UiType.textStyle(12, color: c.textMuted),
        ),
        if (onInhibitAndRetry != null)
          Semantics(
            button: true,
            label: 'Do it differently',
            child: MouseRegion(
              cursor: SystemMouseCursors.click,
              child: GestureDetector(
                key: ValueKey('gi-receipt-inhibit:$messageId'),
                onTap: onInhibitAndRetry,
                child: Text(
                  'Do it differently',
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w500,
                    color: _appleLinkBlue,
                  ),
                ),
              ),
            ),
          ),
        if (onExportSkill != null)
          Semantics(
            button: true,
            label: 'Export skill',
            child: MouseRegion(
              cursor: SystemMouseCursors.click,
              child: GestureDetector(
                key: ValueKey('gi-receipt-export:$messageId'),
                onTap: onExportSkill,
                child: Text(
                  'Export skill',
                  style: UiType.textStyle(
                    12,
                    weight: FontWeight.w500,
                    color: _appleLinkBlue,
                  ),
                ),
              ),
            ),
          ),
      ],
    );
  }
}
