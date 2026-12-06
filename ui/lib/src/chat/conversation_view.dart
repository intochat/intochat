import 'dart:async';

import '../design/prompt_dock.dart';
import '../design/split_stage_canvas.dart';
import '../design/voice_huddle_strip.dart';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:gpt_markdown/gpt_markdown.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart' hide Focus;
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../core/friendly_error_banner.dart';
import '../core/friendly_error_formatter.dart';
import '../core/mention_parser.dart';
import '../primitives/display_primitives.dart';
import '../design/keys.dart';
import '../primitives/button.dart';
import '../theme/ui_colors.dart';
import '../theme/ui_theme.dart';
import '../theme/ui_tokens.dart';
import '../nodes/action_nodes.dart';
import '../nodes/feedback_nodes.dart';

import '../nodes/node_common.dart';
import '../nodes/node_context.dart';
import '../nodes/node_renderer.dart';
import '../theme/brand_visuals.dart';
import '../theme/wire_node_values.dart';
import '../calls/call_api.dart';
import '../calls/call_overlay_shell.dart';
import '../calls/talk_call_session_controller.dart';
import '../calls/web_audio_unlock.dart';
import '../widgets/voice/audio_out.dart';
import '../widgets/voice/mic_stream.dart';
import '../widgets/voice/ui_voice_input.dart';
import 'conversation_controller.dart';
import 'model_label.dart';
import 'model_picker.dart';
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
  });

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
    final result = await FilePicker.platform.pickFiles(withData: true);
    final picked = result?.files.firstOrNull;
    if (picked == null || picked.bytes == null || !mounted) return;
    setState(() => _uploadingAttachment = true);
    try {
      final bytes = picked.bytes!;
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
                child: hasTimelineEntries
                    ? _buildTimeline(context, messages, error)
                    : (empty != null
                          ? renderEmptyState(empty, widget.ctx.deeper())
                          : const SizedBox.shrink()),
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

  bool get _includeInoInCall =>
      parseAvatarKind(widget.avatarKind) == WireAvatarKind.agent;

  void _showCallError(Object error, {required bool videoEnabled}) {
    if (!mounted) return;
    final formatted = FriendlyErrorFormatter.format(
      error,
      action: videoEnabled ? 'start the video call' : 'start the voice call',
    );
    setState(() {
      _lastCallVideoEnabled = videoEnabled;
      _callPlanError = formatted;
    });
  }

  void _openTalkCallOverlay(String conversationId) {
    final talk = widget.ctx.talk;
    if (talk == null) return;
    final talkSession = TalkCallSessionController(
      conversationId: conversationId,
      callTitle: _title,
      connectSocket: () => talk(conversationId),
      mic: (widget.ctx.createMicStream ?? RecordMicStream.new)(),
      out: (widget.ctx.createAudioOut ?? SoLoudAudioOut.new)(),
    );
    showCallOverlay(
      context: context,
      session: talkSession,
      callTitle: _title,
      includeIno: true,
    );
    unawaited(talkSession.connect());
  }

  Future<void> _startCall({required bool videoEnabled}) async {
    if (_startingCall) return;

    // Synchronously unlock Web AudioContext inside the user's button gesture
    // BEFORE awaiting HTTP calls (`POST /ai/calls/start`).
    primeWebAudioFromUserGesture();

    final api = widget.callApi;
    final canonicalId = _canonicalConversationId;
    if (api == null) {
      final talk = _talkConversation;
      if (!videoEnabled && talk != null) {
        _openTalkCallOverlay(talk);
      }
      return;
    }

    if (canonicalId == null) {
      _showCallError(
        'Conversation ID is missing. Reopen this chat and try again.',
        videoEnabled: videoEnabled,
      );
      return;
    }

    setState(() {
      _startingCall = true;
      _lastCallVideoEnabled = videoEnabled;
      _callPlanError = null;
    });

    try {
      final plan = await api.startCall(
        conversationId: canonicalId,
        mode: 'auto',
        includeIno: _includeInoInCall,
        videoEnabled: videoEnabled,
      );
      if (!mounted) return;

      switch (plan.launchKind) {
        case CallLaunchKind.websocketTalk:
          _openTalkCallOverlay(canonicalId);
        case CallLaunchKind.peerRoom:
          showLiveKitCallOverlay(
            context: context,
            api: api,
            conversationId: canonicalId,
            callTitle: _title,
            roomId: plan.roomId,
            includeIno: plan.includeIno,
            initialVideoEnabled: videoEnabled || plan.videoEnabled,
          );
        case CallLaunchKind.directWebRtc:
          final talk = _talkConversation;
          if (!videoEnabled && talk != null) {
            _openTalkCallOverlay(talk);
          } else {
            _showCallError(
              'Direct cloud voice is unavailable in this view. Try starting a local voice or video call.',
              videoEnabled: videoEnabled,
            );
          }
        case CallLaunchKind.unavailable:
        case CallLaunchKind.unknown:
          _showCallError(
            plan.unavailableReason?.trim().isNotEmpty == true
                ? plan.unavailableReason!.trim()
                : 'Calling is currently unavailable.',
            videoEnabled: videoEnabled,
          );
      }
    } catch (error) {
      _showCallError(error, videoEnabled: videoEnabled);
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

  Widget _buildTimeline(
    BuildContext context,
    List<MessageNode> messages,
    ErrorLineNode? error,
  ) {
    final seenIds = <String, int>{};
    final visibleMessages = <MessageNode>[];
    for (final msg in messages) {
      if (_isEmptyFailedAssistantStub(msg)) continue;
      if (msg.id.isNotEmpty) {
        final existingIndex = seenIds[msg.id];
        if (existingIndex != null) {
          visibleMessages[existingIndex] = msg;
          continue;
        }
        seenIds[msg.id] = visibleMessages.length;
      }
      visibleMessages.add(msg);
    }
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
          return Padding(
            padding: const EdgeInsets.only(top: 12),
            child: Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: _maxColumnWidth),
                child: Align(
                  alignment: Alignment.centerLeft,
                  child: ErrorLineView(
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
                              Icon(LucideIcons.hand, size: 14, color: c.accent),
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
                                  setState(() => _chattingAboutWaiting = false);
                                  WidgetsBinding.instance.addPostFrameCallback((
                                    _,
                                  ) {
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
                            for (var i = 0; i < _stagedAttachments.length; i++)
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
                            IconButton(
                              key: const ValueKey('composer-attach'),
                              tooltip: 'Attach a file',
                              onPressed:
                                  _composerEnabled && !_uploadingAttachment
                                  ? () => unawaited(_pickAttachment())
                                  : null,
                              icon: Icon(
                                LucideIcons.paperclip,
                                size: 18,
                                color: c.textMuted,
                              ),
                            ),
                            const SizedBox(width: 2),
                          ],
                          Expanded(
                            child: Focus(
                              onKeyEvent: _handleComposerKey,
                              child: TextField(
                                controller: _controller,
                                focusNode: _composerFocus,
                                enabled:
                                    composer.enabled && widget.ctx.interactive,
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
                                    vertical: 7,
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

  static String _initials(String name) {
    final trimmed = name.trim();
    if (trimmed.isEmpty) return '?';
    final first = trimmed.substring(0, 1);
    final space = trimmed.lastIndexOf(' ');
    if (space > 0 && space + 1 < trimmed.length) {
      return '$first${trimmed.substring(space + 1, space + 2)}'.toUpperCase();
    }
    return first.toUpperCase();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final displayName = sender.displayName.trim().isNotEmpty
        ? sender.displayName.trim()
        : sender.accountId;
    final cards = message.cards ?? const <Node>[];

    return Align(
      key: ValueKey('msg-human:${message.id}'),
      alignment: Alignment.centerLeft,
      child: LayoutBuilder(
        builder: (context, box) => ConstrainedBox(
          constraints: BoxConstraints(
            maxWidth: box.maxWidth.isFinite ? box.maxWidth * 0.78 : 520,
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Container(
                key: ValueKey('msg-avatar:${message.id}'),
                width: 28,
                height: 28,
                margin: const EdgeInsets.only(top: 18, right: 10),
                decoration: BoxDecoration(
                  color: c.accentTint,
                  shape: BoxShape.circle,
                  border: Border.all(color: c.accentBorder),
                ),
                child: Center(
                  child: Text(
                    _initials(displayName),
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w600,
                      color: c.accent,
                    ),
                  ),
                ),
              ),
              Flexible(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Padding(
                      padding: const EdgeInsets.only(left: 2, bottom: 4),
                      child: Text(
                        displayName,
                        key: ValueKey('msg-speaker:${message.id}'),
                        style: UiType.textStyle(
                          12,
                          weight: FontWeight.w600,
                          color: c.textMuted,
                        ),
                      ),
                    ),
                    if (message.text.isNotEmpty)
                      UiCopyableMessage(
                        copyText: (_) => message.text,
                        child: Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 16,
                            vertical: 11,
                          ),
                          decoration: BoxDecoration(
                            color: c.surfaceCard,
                            border: Border.all(color: c.borderHairline),
                            borderRadius: BorderRadius.only(
                              topLeft: Radius.circular(tokens.bubble),
                              topRight: Radius.circular(tokens.bubble),
                              bottomRight: Radius.circular(tokens.bubble),
                              bottomLeft: const Radius.circular(6),
                            ),
                          ),
                          child: Text(
                            message.text,
                            style: UiType.textStyle(
                              14,
                              color: c.textStrong,
                              height: 1.5,
                            ),
                          ),
                        ),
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
            ],
          ),
        ),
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
  });

  final MessageNode message;
  final NodeContext ctx;
  final Map<String, String> modelNames;
  final String? textOverride;
  final bool readAloud;
  final bool reading;
  final ValueChanged<String>? onReadAloud;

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
            if (text.isNotEmpty)
              GptMarkdownTheme(
                gptThemeData: GptMarkdownThemeData(
                  brightness: Theme.of(context).brightness,
                  h1: Theme.of(context).textTheme.headlineSmall?.copyWith(
                    color: c.textStrong,
                    fontFamily: 'Inter',
                    fontWeight: FontWeight.w600,
                  ),
                  h2: Theme.of(context).textTheme.titleLarge?.copyWith(
                    color: c.textStrong,
                    fontFamily: 'Inter',
                    fontWeight: FontWeight.w600,
                  ),
                  h3: Theme.of(context).textTheme.titleMedium?.copyWith(
                    color: c.textStrong,
                    fontFamily: 'Inter',
                    fontWeight: FontWeight.w600,
                  ),
                  h4: Theme.of(context).textTheme.titleSmall?.copyWith(
                    color: c.textStrong,
                    fontFamily: 'Inter',
                    fontWeight: FontWeight.w600,
                  ),
                  hrLineColor: c.borderHairline,
                  highlightColor: c.surfaceSunk,
                ),
                child: GptMarkdown(
                  text,
                  style: UiAssistantMessage.textStyleOf(context),
                ),
              ),
            if (isRunning) ...[
              if (text.isNotEmpty) const SizedBox(height: 6),
              WorkingSpinner(size: 14, color: c.working),
            ],
          ],
        ),
        below: [
          for (final a in attachments)
            parseAttachmentKind(a.kind) == WireAttachmentKind.voiceNote
                ? VoiceClipCard(attachment: a, ctx: ctx)
                : AttachmentPreviewCard(attachment: a, ctx: ctx),
          for (final card in cards) NodeRenderer.render(card, ctx),
          if (message.error case final error?)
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
          if (failedRetry != null)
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
            duration: UiTokens.of(context).fast,
            width: 34,
            height: 34,
            decoration: BoxDecoration(
              color: enabled ? c.accent : c.surfaceSunk,
              borderRadius: BorderRadius.circular(UiTokens.of(context).button),
            ),
            child: Center(
              child: busy
                  ? WorkingSpinner(size: 14, color: c.onAccent)
                  : Icon(
                      LucideIcons.arrowUp,
                      size: 16,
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
