import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../design/patterns/patterns.dart';
import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../wire/wire.dart';
import 'chat_entry_decorations.dart';

class ChatEntryAttachmentItem {
  const ChatEntryAttachmentItem({
    required this.id,
    required this.kind,
    required this.fileName,
  });

  final String id;
  final String kind;
  final String fileName;
}

class ChatThreadSelfTile extends StatelessWidget {
  const ChatThreadSelfTile({
    super.key,
    required this.entryId,
    required this.text,
    this.attachments = const [],
    this.embeds = const [],
    this.threadReplyCount = 0,
    this.onOpenSubThread,
    this.reactions = const [],
  });

  final String entryId;
  final String text;
  final List<ChatEntryAttachmentItem> attachments;
  final List<Widget> embeds;
  final int threadReplyCount;
  final VoidCallback? onOpenSubThread;
  final List<ChatReactionItem> reactions;

  @override
  Widget build(BuildContext context) {
    return Align(
      alignment: Alignment.centerRight,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.end,
        mainAxisSize: MainAxisSize.min,
        children: [
          if (attachments.isNotEmpty) ...[
            UiAttachmentChipWrap(
              alignment: WrapAlignment.end,
              children: [
                for (final att in attachments)
                  UiAttachmentChip.fromKind(
                    key: ValueKey('chat-attachment-chip:${att.id}'),
                    kind: att.kind,
                    fileName: att.fileName,
                    compact: true,
                  ),
              ],
            ),
            if (text.isNotEmpty) const SizedBox(height: 6),
          ],
          if (text.isNotEmpty)
            UiUserBubble(
              key: ValueKey('msg-self:$entryId'),
              child: SelectableText(text),
            ),
          ...embeds,
          if (threadReplyCount > 0 && onOpenSubThread != null)
            ChatSubThreadPill(
              entryId: entryId,
              replyCount: threadReplyCount,
              onTap: onOpenSubThread!,
            ),
          if (reactions.isNotEmpty) ...[
            const SizedBox(height: 4),
            ChatReactionRow(reactions: reactions),
          ],
        ],
      ),
    );
  }
}

class ChatThreadPeerTile extends StatelessWidget {
  const ChatThreadPeerTile({
    super.key,
    required this.entryId,
    required this.senderName,
    required this.text,
    this.senderAvatarUrl,
    this.attachments = const [],
    this.embeds = const [],
    this.threadReplyCount = 0,
    this.onOpenSubThread,
    this.reactions = const [],
  });

  final String entryId;
  final String senderName;
  final String? senderAvatarUrl;
  final String text;
  final List<ChatEntryAttachmentItem> attachments;
  final List<Widget> embeds;
  final int threadReplyCount;
  final VoidCallback? onOpenSubThread;
  final List<ChatReactionItem> reactions;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Align(
      alignment: Alignment.centerLeft,
      child: UiPeerMessageBubble(
        senderName: senderName,
        senderAvatarUrl: senderAvatarUrl,
        bubbleKey: ValueKey('msg-peer:$entryId'),
        body: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            if (attachments.isNotEmpty) ...[
              UiAttachmentChipWrap(
                children: [
                  for (final att in attachments)
                    UiAttachmentChip.fromKind(
                      key: ValueKey('chat-attachment-chip:${att.id}'),
                      kind: att.kind,
                      fileName: att.fileName,
                      compact: true,
                    ),
                ],
              ),
              if (text.isNotEmpty) const SizedBox(height: 6),
            ],
            if (text.isNotEmpty)
              SelectableText(
                text,
                style: UiType.textStyle(14, color: c.textStrong, height: 1.45),
              ),
            ...embeds,
            if (threadReplyCount > 0 && onOpenSubThread != null)
              ChatSubThreadPill(
                entryId: entryId,
                replyCount: threadReplyCount,
                onTap: onOpenSubThread!,
              ),
            if (reactions.isNotEmpty) ...[
              const SizedBox(height: 4),
              ChatReactionRow(reactions: reactions),
            ],
          ],
        ),
      ),
    );
  }
}

class ChatThreadAssistantTile extends StatelessWidget {
  const ChatThreadAssistantTile({
    super.key,
    this.entryId,
    required this.text,
    this.modelLabel,
    this.roomOnly = false,
    this.streaming = false,
    this.toolNames = const [],
    this.reactions = const [],
    this.embeds = const [],
    this.threadReplyCount = 0,
    this.onOpenSubThread,
    this.errorText,
    this.giReceipt,
    this.copied = false,
    this.onCopy,
    this.onRetry,
  });

  final String? entryId;
  final String text;
  final String? modelLabel;
  final bool roomOnly;
  final bool streaming;
  final List<String> toolNames;
  final List<ChatReactionItem> reactions;
  final List<Widget> embeds;
  final int threadReplyCount;
  final VoidCallback? onOpenSubThread;
  final String? errorText;
  final UiGiTurnReceipt? giReceipt;
  final bool copied;
  final VoidCallback? onCopy;
  final VoidCallback? onRetry;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final trimmedError = errorText?.trim();
    return UiAssistantMessage(
      keepActionsVisible: copied,
      model: modelLabel,
      modelIcon: streaming ? WorkingSpinner(size: 11, color: c.accent) : null,
      giReceipt: giReceipt,
      actions: [
        if (!streaming && onCopy != null)
          UiMessageAction(
            icon: copied ? LucideIcons.check : LucideIcons.copy,
            hint: copied ? 'Copied' : 'Copy reply',
            onTap: onCopy!,
          ),
        if (!streaming && onRetry != null)
          UiMessageAction(
            icon: LucideIcons.rotateCcw,
            hint: 'Regenerate reply',
            onTap: onRetry!,
          ),
      ],
      above: [
        if (roomOnly) const ChatRoomOnlyBadge(),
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
        ...embeds,
        if (threadReplyCount > 0 && entryId != null && onOpenSubThread != null)
          ChatSubThreadPill(
            entryId: entryId!,
            replyCount: threadReplyCount,
            onTap: onOpenSubThread!,
          ),
        if (reactions.isNotEmpty) ChatReactionRow(reactions: reactions),
        if (trimmedError != null && trimmedError.isNotEmpty)
          UiInlineErrorBanner(message: trimmedError),
      ],
    );
  }
}
