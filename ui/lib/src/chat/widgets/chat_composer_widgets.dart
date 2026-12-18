import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../design/patterns/patterns.dart';
import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

class ChatStopHintBar extends StatelessWidget {
  const ChatStopHintBar({
    super.key,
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

class ChatActiveContextChip extends StatelessWidget {
  const ChatActiveContextChip({super.key, required this.label, this.onClear});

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

class ChatWaitingReturnBanner extends StatelessWidget {
  const ChatWaitingReturnBanner({super.key, required this.onReturn});

  final VoidCallback onReturn;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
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
              onPressed: onReturn,
            ),
          ],
        ),
      ),
    );
  }
}

class ChatMentionPills extends StatelessWidget {
  const ChatMentionPills({
    super.key,
    required this.candidates,
    required this.selectedIndex,
    required this.onSelect,
  });

  final List<String> candidates;
  final int selectedIndex;
  final ValueChanged<String> onSelect;

  @override
  Widget build(BuildContext context) {
    final clamped = selectedIndex.clamp(0, candidates.length - 1);
    return Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: Wrap(
        key: const ValueKey('composer-mention-pills'),
        spacing: 6,
        runSpacing: 6,
        children: [
          for (var i = 0; i < candidates.length; i++)
            UiMixButton.preset(
              key: ValueKey('composer-mention-${candidates[i]}'),
              label: '@${candidates[i]}',
              style: i == clamped
                  ? UiMixButtonStyle.primary
                  : UiMixButtonStyle.secondary,
              compact: true,
              onPressed: () => onSelect(candidates[i]),
            ),
        ],
      ),
    );
  }
}

/// Shared descriptor for a staged attachment chip rendered above the composer.
class ChatStagedAttachmentItem {
  const ChatStagedAttachmentItem({
    required this.id,
    required this.kind,
    required this.label,
    required this.chipKey,
    required this.onRemove,
  });

  final String id;
  final String kind;
  final String label;
  final Key chipKey;
  final VoidCallback onRemove;
}

class ChatStagedAttachmentsBar extends StatelessWidget {
  const ChatStagedAttachmentsBar({
    super.key,
    required this.items,
    this.compact = false,
    this.spacing = 6,
    this.padding = const EdgeInsets.only(bottom: 8),
  });

  final List<ChatStagedAttachmentItem> items;
  final bool compact;
  final double spacing;
  final EdgeInsetsGeometry padding;

  @override
  Widget build(BuildContext context) {
    if (items.isEmpty) return const SizedBox.shrink();
    return Padding(
      padding: padding,
      child: UiAttachmentChipWrap(
        spacing: spacing,
        children: [
          for (final item in items)
            UiAttachmentChip.fromKind(
              key: item.chipKey,
              kind: item.kind,
              fileName: item.label,
              compact: compact,
              onRemove: item.onRemove,
            ),
        ],
      ),
    );
  }
}
