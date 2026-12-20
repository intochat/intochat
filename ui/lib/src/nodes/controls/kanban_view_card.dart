part of 'kanban_view.dart';

class _Card extends StatelessWidget {
  const _Card({
    super.key,
    required this.card,
    required this.isSelected,
    required this.colors,
    required this.enabled,
    required this.onSelect,
    required this.onLeft,
    required this.onRight,
  });

  final KanbanCardItem card;
  final bool isSelected;
  final UiColors colors;
  final bool enabled;
  final VoidCallback? onSelect;
  final VoidCallback? onLeft;
  final VoidCallback? onRight;

  @override
  Widget build(BuildContext context) {
    final subtitle = card.subtitle ?? '';
    final tag = card.tag ?? '';
    final assignee = card.assignee ?? '';
    final tile = Semantics(
      identifier: 'card:${card.id}',
      selected: isSelected,
      child: Material(
        color: colors.surfaceCard,
        borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
        child: InkWell(
          borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
          onTap: onSelect,
          child: Container(
            padding: const EdgeInsets.all(8),
            decoration: BoxDecoration(
              borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
              border: Border.all(
                color: isSelected ? colors.accent : colors.borderHairline,
              ),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Row(
                  children: [
                    Expanded(
                      child: Text(
                        card.title,
                        style: TextStyle(
                          fontSize: 12,
                          fontWeight: FontWeight.w600,
                          color: colors.textStrong,
                        ),
                      ),
                    ),
                    if (onLeft != null)
                      _Arrow(
                        key: ValueKey('left:${card.id}'),
                        icon: LucideIcons.arrowLeft,
                        tooltip: 'Move left',
                        colors: colors,
                        onPressed: onLeft!,
                      ),
                    if (onRight != null)
                      _Arrow(
                        key: ValueKey('right:${card.id}'),
                        icon: LucideIcons.arrowRight,
                        tooltip: 'Move right',
                        colors: colors,
                        onPressed: onRight!,
                      ),
                  ],
                ),
                if (subtitle.isNotEmpty) ...[
                  const SizedBox(height: 2),
                  Text(
                    subtitle,
                    style: TextStyle(fontSize: 12, color: colors.textMuted),
                  ),
                ],
                if (tag.isNotEmpty || assignee.isNotEmpty) ...[
                  const SizedBox(height: 6),
                  Row(
                    children: [
                      if (tag.isNotEmpty)
                        Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 6,
                            vertical: 1,
                          ),
                          decoration: BoxDecoration(
                            color: colors.accentTint,
                            borderRadius: BorderRadius.circular(4),
                          ),
                          child: Text(
                            tag,
                            style: TextStyle(
                              fontSize: 12,
                              fontWeight: FontWeight.w600,
                              color: colors.accent,
                            ),
                          ),
                        ),
                      const Spacer(),
                      if (assignee.isNotEmpty)
                        Text(
                          assignee,
                          style: TextStyle(
                            fontSize: 12,
                            color: colors.textMuted,
                          ),
                        ),
                    ],
                  ),
                ],
              ],
            ),
          ),
        ),
      ),
    );
    if (!enabled) return tile;
    return LongPressDraggable<String>(
      data: card.id,
      feedback: Material(
        elevation: 6,
        borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
        child: SizedBox(width: 200, child: tile),
      ),
      childWhenDragging: Opacity(opacity: 0.4, child: tile),
      child: tile,
    );
  }
}

class _Arrow extends StatelessWidget {
  const _Arrow({
    super.key,
    required this.icon,
    required this.tooltip,
    required this.colors,
    required this.onPressed,
  });

  final IconData icon;
  final String tooltip;
  final UiColors colors;
  final VoidCallback onPressed;

  @override
  Widget build(BuildContext context) => UiMixIconButton(
    tooltip: tooltip,
    size: 20,
    icon: icon,
    iconSize: 12,
    iconColor: colors.textMuted,
    onPressed: onPressed,
  );
}
