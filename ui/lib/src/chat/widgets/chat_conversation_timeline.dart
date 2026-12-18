import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../design/patterns/patterns.dart';
import '../../nodes/actions/button_nodes.dart';
import '../../nodes/feedback/empty_and_error_nodes.dart';
import '../../nodes/node_context.dart';
import '../../wire/wire.dart';
import '../conversation_controller.dart';
import 'chat_assistant_message_bubble.dart';
import 'chat_message_bubbles.dart';
import 'chat_stall_recovery_card.dart';
import 'chat_timeline_helpers.dart';

class ChatConversationTimeline extends StatelessWidget {
  const ChatConversationTimeline({
    super.key,
    required this.scrollController,
    required this.maxColumnWidth,
    required this.messages,
    required this.error,
    required this.messageFirstSeenAt,
    required this.models,
    required this.conversation,
    required this.ctx,
    required this.readAloud,
    this.giReceipts,
    this.onErrorAction,
    this.onSwitchToSpark,
    this.onInhibitAndRetry,
    this.onExportSkill,
  });

  final ScrollController scrollController;
  final double maxColumnWidth;
  final List<MessageNode> messages;
  final ErrorLineNode? error;
  final Map<String, DateTime> messageFirstSeenAt;
  final List<ModelChoice>? models;
  final ConversationController conversation;
  final NodeContext ctx;
  final bool readAloud;
  final Map<String, UiGiTurnReceipt>? giReceipts;
  final VoidCallback? onErrorAction;
  final VoidCallback? onSwitchToSpark;
  final void Function(MessageNode message, UiGiTurnReceipt receipt)?
  onInhibitAndRetry;
  final void Function(MessageNode message, UiGiTurnReceipt receipt)?
  onExportSkill;

  @override
  Widget build(BuildContext context) {
    final visibleMessages = deduplicateChatTimelineMessages(
      messages,
      seenAt: messageFirstSeenAt,
    );
    final hasError = error != null;
    final itemCount = visibleMessages.length + (hasError ? 1 : 0);
    final modelNames = buildChatModelNames(models);

    return ListView.builder(
      controller: scrollController,
      reverse: true,
      padding: const EdgeInsets.fromLTRB(24, 24, 24, 16),
      itemCount: itemCount,
      itemBuilder: (context, reversedIndex) {
        if (hasError && reversedIndex == 0) {
          final err = error!;
          final isStall = isChatStallOrTimeoutError(err);
          return Padding(
            padding: const EdgeInsets.only(top: 12),
            child: UiCenteredTimelineColumn(
              maxWidth: maxColumnWidth,
              child: Align(
                alignment: Alignment.centerLeft,
                child: isStall
                    ? ChatStallRecoveryCard(
                        key: const ValueKey('timeline-stall-recovery-card'),
                        error: err,
                        onSwitchToSpark: onSwitchToSpark,
                        onRetry:
                            onErrorAction ??
                            ((err.action != null &&
                                    err.action!.enabled &&
                                    ctx.interactive)
                                ? () => unawaited(
                                    pressCommand(
                                      err.action!.key,
                                      err.action!.command,
                                      ctx,
                                      context,
                                    ),
                                  )
                                : null),
                      )
                    : ErrorLineView(
                        node: err,
                        ctx: ctx.deeper(),
                        onAction: onErrorAction,
                      ),
              ),
            ),
          );
        }

        final msgOffset = hasError ? reversedIndex - 1 : reversedIndex;
        final messageIndex = visibleMessages.length - 1 - msgOffset;
        final msg = visibleMessages[messageIndex];
        final pendingText = conversation.pendingTextFor(msg);
        final sender = msg.sender;
        final isSelf = sender != null
            ? sender.kind == SenderKind.self
            : parseMessageRole(msg.role) == WireMessageRole.user;
        final isOtherHuman = sender != null && sender.kind == SenderKind.human;
        final receipt = giReceipts?[msg.id];

        return Padding(
          key: ValueKey('msg:${msg.id}'),
          padding: const EdgeInsets.symmetric(vertical: 8),
          child: UiCenteredTimelineColumn(
            maxWidth: maxColumnWidth,
            child: isSelf
                ? ChatUserMessageBubble(message: msg, ctx: ctx.deeper())
                : isOtherHuman
                ? ChatOtherHumanMessageBubble(
                    message: msg,
                    sender: sender,
                    ctx: ctx.deeper(),
                  )
                : ChatAssistantMessageBubble(
                    message: msg,
                    ctx: ctx.deeper(),
                    modelNames: modelNames,
                    textOverride: pendingText,
                    readAloud: readAloud,
                    reading: conversation.readingMessageId == msg.id,
                    onReadAloud: (text) =>
                        unawaited(conversation.toggleReadAloud(msg.id, text)),
                    giReceipt: receipt,
                    onSwitchToSpark: onSwitchToSpark,
                    onInhibitAndRetry:
                        receipt != null && onInhibitAndRetry != null
                        ? () => onInhibitAndRetry!(msg, receipt)
                        : null,
                    onExportSkill: receipt != null && onExportSkill != null
                        ? () => onExportSkill!(msg, receipt)
                        : null,
                  ),
          ),
        );
      },
    );
  }
}
