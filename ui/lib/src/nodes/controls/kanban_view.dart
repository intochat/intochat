import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/actions/icon_button.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/icons/ui_icon.dart';
import '../node_context.dart';
part 'kanban_view_card.dart';

Widget renderKanbanView(KanbanViewNode node, NodeContext ctx) {
  final props = KanbanProps.fromJson(ctx.childProps);
  final selectedId = props.selectedCardId ?? node.selectedCardId;
  final enabled = props.isEnabled && ctx.interactive;
  final columns = props.columns;

  List<KanbanCardItem> cardsOf(String columnId) => [
    for (final card in props.cards)
      if (card.columnId == columnId) card,
  ];

  void Function()? moveTo(KanbanCardItem card, KanbanColumnItem? column) =>
      !enabled || column == null || column.id == card.columnId
      ? null
      : () => ctx.act('.', 'control.moveCard', {
          'cardId': card.id,
          'columnId': column.id,
          'index': cardsOf(column.id).length,
        });

  return Semantics(
    container: true,
    explicitChildNodes: true,
    label: controlNameOf(props.automationName, props.title, node.key),
    enabled: enabled,
    child: Builder(
      builder: (context) {
        final c = UiColors.of(context);
        return Container(
          padding: const EdgeInsets.all(12),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(UiTokens.of(context).card),
            border: Border.all(color: c.borderHairline),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: [
              Row(
                children: [
                  Icon(LucideIcons.folderKanban, size: 15, color: c.accent),
                  const SizedBox(width: 6),
                  Text(
                    props.title,
                    style: TextStyle(
                      fontSize: 13,
                      fontWeight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 10),
              SingleChildScrollView(
                scrollDirection: Axis.horizontal,
                child: Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    for (final (index, column) in columns.indexed) ...[
                      if (index > 0) const SizedBox(width: 10),
                      _Column(
                        key: ValueKey('${node.key}/column:${column.id}'),
                        column: column,
                        cards: cardsOf(column.id),
                        colors: c,
                        enabled: enabled,
                        accept: (cardId) => props.cards
                            .where((card) => card.id == cardId)
                            .map((card) => moveTo(card, column))
                            .firstOrNull,
                        card: (card) => _Card(
                          key: ValueKey('${node.key}/${card.id}'),
                          card: card,
                          isSelected: card.id == selectedId,
                          colors: c,
                          enabled: enabled,
                          onSelect: enabled && card.id != selectedId
                              ? () => ctx.act('.', 'control.select', {
                                  'id': card.id,
                                })
                              : null,
                          onLeft: moveTo(
                            card,
                            index > 0 ? columns[index - 1] : null,
                          ),
                          onRight: moveTo(
                            card,
                            index + 1 < columns.length
                                ? columns[index + 1]
                                : null,
                          ),
                        ),
                      ),
                    ],
                  ],
                ),
              ),
            ],
          ),
        );
      },
    ),
  );
}

class _Column extends StatelessWidget {
  const _Column({
    super.key,
    required this.column,
    required this.cards,
    required this.colors,
    required this.enabled,
    required this.accept,
    required this.card,
  });

  final KanbanColumnItem column;
  final List<KanbanCardItem> cards;
  final UiColors colors;
  final bool enabled;
  final void Function()? Function(String cardId) accept;
  final Widget Function(KanbanCardItem card) card;

  @override
  Widget build(BuildContext context) {
    final limit = column.wipLimit;
    final count = limit == null ? '${cards.length}' : '${cards.length}/$limit';
    final icon = column.icon == null ? null : uiIcon(column.icon!);
    return DragTarget<String>(
      onWillAcceptWithDetails: (details) =>
          enabled && accept(details.data) != null,
      onAcceptWithDetails: (details) => accept(details.data)?.call(),
      builder: (context, candidates, rejected) {
        final hovering = candidates.isNotEmpty;
        return Semantics(
          identifier: 'column:${column.id}',
          child: Container(
            width: 220,
            padding: const EdgeInsets.all(10),
            decoration: BoxDecoration(
              color: hovering ? colors.accentTint : colors.surfaceSunk,
              borderRadius: BorderRadius.circular(UiTokens.of(context).sm),
              border: Border.all(
                color: hovering ? colors.accent : colors.borderHairline,
              ),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              mainAxisSize: MainAxisSize.min,
              children: [
                Row(
                  children: [
                    if (icon != null) ...[
                      Icon(icon, size: 13, color: colors.textMuted),
                      const SizedBox(width: 6),
                    ],
                    Expanded(
                      child: Text(
                        column.title,
                        style: TextStyle(
                          fontSize: 12,
                          fontWeight: FontWeight.w600,
                          color: colors.textStrong,
                        ),
                      ),
                    ),
                    Text(
                      count,
                      style: TextStyle(
                        fontSize: 12,
                        fontWeight: FontWeight.w600,
                        color: colors.textMuted,
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 8),
                if (cards.isEmpty)
                  Padding(
                    padding: const EdgeInsets.symmetric(vertical: 12),
                    child: Text(
                      'No cards',
                      textAlign: TextAlign.center,
                      style: TextStyle(fontSize: 12, color: colors.textSubtle),
                    ),
                  ),
                for (final (index, item) in cards.indexed) ...[
                  if (index > 0) const SizedBox(height: 6),
                  card(item),
                ],
              ],
            ),
          ),
        );
      },
    );
  }
}
