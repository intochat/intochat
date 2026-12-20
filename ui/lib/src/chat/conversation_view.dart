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
part 'conversation_view_draft.dart';
part 'conversation_view_actions.dart';
part 'conversation_view_build.dart';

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

  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildView(context);
}
