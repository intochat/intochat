import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../theme/colors/ui_colors.dart';

import 'package:intochat_os_flutter_shell/src/chat/patterns/patterns.dart';

import '../../nodes/core/node_renderer.dart';
import '../../nodes/node_context.dart';
import '../chat_helpers.dart';
import '../ui_copyable_message.dart';
import '../voice_clip_card.dart';

class ChatUserMessageBubble extends StatelessWidget {
  const ChatUserMessageBubble({
    super.key,
    required this.message,
    required this.ctx,
  });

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
                        color: UiColors.of(context).surface,
                        borderRadius: BorderRadius.circular(18),
                      ),
                      child: Text(
                        message.text,
                        style: const TextStyle(
                          color: Colors.white,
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

class ChatOtherHumanMessageBubble extends StatelessWidget {
  const ChatOtherHumanMessageBubble({
    super.key,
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
    final attachments = message.attachments ?? const <AttachmentNode>[];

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
        below: [
          for (final attachment in attachments)
            parseAttachmentKind(attachment.kind) == WireAttachmentKind.voiceNote
                ? VoiceClipCard(attachment: attachment, ctx: ctx)
                : AttachmentPreviewCard(attachment: attachment, ctx: ctx),
          for (final card in cards) NodeRenderer.render(card, ctx),
        ],
      ),
    );
  }
}
