import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

class ChatReactionItem {
  const ChatReactionItem({required this.emoji, required this.count});

  final String emoji;
  final int count;
}

class ChatReactionRow extends StatelessWidget {
  const ChatReactionRow({super.key, required this.reactions});

  final List<ChatReactionItem> reactions;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Wrap(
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
              '${reaction.emoji} ${reaction.count}',
              style: UiType.textStyle(11.5, color: c.textBody),
            ),
          ),
      ],
    );
  }
}

class ChatSubThreadPill extends StatelessWidget {
  const ChatSubThreadPill({
    super.key,
    required this.entryId,
    required this.replyCount,
    required this.onTap,
  });

  final String entryId;
  final int replyCount;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.only(top: 4),
      child: InkWell(
        key: ValueKey('open-sub-thread:$entryId'),
        onTap: onTap,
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
  }
}

class ChatRoomOnlyBadge extends StatelessWidget {
  const ChatRoomOnlyBadge({super.key});

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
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
    );
  }
}

class ChatWorkProgressBar extends StatelessWidget {
  const ChatWorkProgressBar({
    super.key,
    required this.progress,
    required this.title,
    required this.done,
    required this.total,
    required this.cancelling,
    this.canCancel = false,
    this.onCancel,
  });

  final double? progress;
  final String? title;
  final int done;
  final int total;
  final bool cancelling;
  final bool canCancel;
  final VoidCallback? onCancel;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.fromLTRB(4, 2, 4, 6),
      child: Row(
        children: [
          Expanded(
            child: LinearProgressIndicator(value: progress, minHeight: 4),
          ),
          const SizedBox(width: 8),
          Text(
            cancelling
                ? 'Stopping ${title ?? 'import'}…'
                : (total > 0
                      ? '${title ?? 'Importing'} · $done/$total (${((done / total).clamp(0.0, 1.0) * 100).round()}%)'
                      : '${title ?? 'Importing'}…'),
            style: UiType.tabularStyle(11.5, color: c.textMuted),
          ),
          if (canCancel) ...[
            const SizedBox(width: 4),
            UiMixIconButton(
              key: const ValueKey('chat-work-cancel'),
              icon: LucideIcons.x,
              tooltip: 'Stop import',
              size: 22,
              iconSize: 13,
              onPressed: cancelling ? null : onCancel,
            ),
          ],
        ],
      ),
    );
  }
}
