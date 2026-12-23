import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart' hide Focus;

import 'package:intochat_os_flutter_shell/src/chat/patterns/patterns.dart';
import '../nodes/actions/button_nodes.dart';
import '../nodes/core/node_renderer.dart';
import '../nodes/feedback/empty_and_error_nodes.dart';
import '../nodes/node_context.dart';
import '../primitives/primitives.dart';
import '../theme/colors/ui_colors.dart';
import '../theme/mix/ui_theme.dart';
import '../wire/wire.dart';
import 'model_picker.dart';
import 'widgets/chat_assistant_message_bubble.dart';
import 'widgets/chat_message_bubbles.dart';
import 'widgets/chat_timeline_helpers.dart';

class ConversationView extends StatefulWidget {
  const ConversationView({
    super.key,
    required this.node,
    required this.ctx,
    this.title,
    this.models,
    this.activeModelId,
    this.selectModel,
  });

  final ConversationNode node;
  final NodeContext ctx;
  final String? title;
  final List<ModelChoice>? models;
  final String? activeModelId;
  final ModelSelectNode? selectModel;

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
  final _draft = TextEditingController();
  final _focus = FocusNode(debugLabel: 'ConversationComposer');
  final _seenAt = <String, DateTime>{};
  bool _submitting = false;

  @override
  void dispose() {
    _draft.dispose();
    _focus.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    final text = _draft.text.trim();
    if (_submitting || text.isEmpty || !widget.node.composer.enabled) return;
    setState(() => _submitting = true);
    try {
      final cmd = widget.node.composer.onSubmit;
      await widget.ctx.act(cmd.target, cmd.signal, <String, dynamic>{
        if (cmd.args case final Map<String, dynamic> args) ...args,
        'text': text,
      });
      if (mounted) _draft.clear();
    } finally {
      if (mounted) setState(() => _submitting = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final messages = deduplicateChatTimelineMessages(
      widget.node.messages,
      seenAt: _seenAt,
    );
    final models = widget.models;
    final selectModel = widget.selectModel;

    return Column(
      children: [
        if ((widget.title != null && widget.title!.isNotEmpty) ||
            (models != null && models.isNotEmpty))
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
            child: Row(
              children: [
                if (widget.title case final title? when title.isNotEmpty)
                  Expanded(
                    child: Text(
                      title,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        14,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                  ),
                if (models != null && models.isNotEmpty)
                  ModelPickerButton(
                    models: models,
                    activeModelId: widget.activeModelId,
                    enabled: widget.ctx.interactive && selectModel != null,
                    onSelect: selectModel == null
                        ? null
                        : (id) => unawaited(
                            widget.ctx.act(
                              selectModel.onSubmit.target,
                              selectModel.onSubmit.signal,
                              <String, dynamic>{'modelId': id},
                            ),
                          ),
                  ),
              ],
            ),
          ),
        Expanded(
          child: messages.isEmpty && widget.node.empty != null
              ? Center(child: NodeRenderer.render(widget.node.empty!, widget.ctx))
              : ListView.builder(
                  reverse: true,
                  padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
                  itemCount: messages.length,
                  itemBuilder: (context, index) {
                    final msg = messages[messages.length - 1 - index];
                    final isUser =
                        parseMessageRole(msg.role) == WireMessageRole.user;
                    return Padding(
                      padding: const EdgeInsets.only(bottom: 12),
                      child: isUser
                          ? ChatUserMessageBubble(
                              message: msg,
                              ctx: widget.ctx,
                            )
                          : ChatAssistantMessageBubble(
                              message: msg,
                              ctx: widget.ctx,
                            ),
                    );
                  },
                ),
        ),
        if (widget.node.error case final error?)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
            child: ErrorLineView(node: error, ctx: widget.ctx),
          ),
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 8, 16, 14),
          child: Row(
            children: [
              Expanded(
                child: Focus(
                  onKeyEvent: (_, event) {
                    if (event is KeyDownEvent &&
                        event.logicalKey == LogicalKeyboardKey.enter &&
                        !HardwareKeyboard.instance.isShiftPressed) {
                      unawaited(_submit());
                      return KeyEventResult.handled;
                    }
                    return KeyEventResult.ignored;
                  },
                  child: TextField(
                    controller: _draft,
                    focusNode: _focus,
                    enabled: widget.node.composer.enabled && widget.ctx.interactive,
                    minLines: 1,
                    maxLines: 5,
                    decoration: InputDecoration(
                      isDense: true,
                      hintText: widget.node.composer.placeholder,
                      border: OutlineInputBorder(
                        borderRadius: BorderRadius.circular(12),
                      ),
                    ),
                  ),
                ),
              ),
              const SizedBox(width: 8),
              if (widget.node.stop case final stop?)
                UiMixButton.preset(
                  label: stop.label,
                  style: UiMixButtonStyle.secondary,
                  compact: true,
                  onPressed: stop.enabled && widget.ctx.interactive
                      ? () => pressCommand(stop.key, stop.command, widget.ctx, context)
                      : null,
                )
              else
                ListenableBuilder(
                  listenable: _draft,
                  builder: (_, _) => UiComposerSubmitButton(
                    enabled: widget.node.composer.enabled &&
                        widget.ctx.interactive &&
                        _draft.text.trim().isNotEmpty,
                    busy: _submitting,
                    onSend: () => unawaited(_submit()),
                  ),
                ),
            ],
          ),
        ),
      ],
    );
  }
}
