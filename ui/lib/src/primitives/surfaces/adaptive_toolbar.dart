import 'package:flutter/material.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';
import '../actions/overflow_safe_action_row.dart';

/// Responsive section or detail toolbar (`FigCraft` `Navigation/AdaptiveToolbar`)
/// pairing a title/subtitle block with an overflow-safe action row so titles
/// and trailing actions never squeeze button labels into ellipsis.
final class UiAdaptiveToolbar extends StatelessWidget {
  const UiAdaptiveToolbar({
    super.key,
    required this.title,
    this.subtitle,
    this.actions = const [],
    this.actionItems,
    this.maxVisibleActions = 3,
    this.overflowLabel = 'More',
    this.leading,
    this.trailing,
    this.compactBreakpoint = 520,
    this.padding = const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
  });

  final String title;
  final String? subtitle;
  final List<Widget> actions;
  final List<UiOverflowActionItem>? actionItems;
  final int maxVisibleActions;
  final String overflowLabel;
  final Widget? leading;
  final Widget? trailing;
  final double compactBreakpoint;
  final EdgeInsetsGeometry padding;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final hasActions =
        actions.isNotEmpty || (actionItems != null && actionItems!.isNotEmpty);
    final cleanSub = subtitle?.trim();

    final titleBlock = Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        if (title.trim().isNotEmpty)
          Text(
            title,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: UiType.textStyle(
              15,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
        if (cleanSub != null && cleanSub.isNotEmpty) ...[
          const SizedBox(height: 2),
          Text(
            cleanSub,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: UiType.textStyle(12.5, color: c.textMuted),
          ),
        ],
      ],
    );

    final actionBar = hasActions
        ? UiOverflowSafeActionRow(
            actions: actions,
            items: actionItems,
            maxVisible: maxVisibleActions,
            overflowLabel: overflowLabel,
            alignment: MainAxisAlignment.end,
          )
        : null;

    return Container(
      padding: padding,
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: LayoutBuilder(
        builder: (context, constraints) {
          final stackCompact =
              constraints.hasBoundedWidth &&
              constraints.maxWidth < compactBreakpoint &&
              actionBar != null;
          if (stackCompact) {
            return Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Row(
                  children: [
                    if (leading != null) ...[
                      leading!,
                      const SizedBox(width: 10),
                    ],
                    Expanded(child: titleBlock),
                    if (trailing != null) ...[
                      const SizedBox(width: 10),
                      trailing!,
                    ],
                  ],
                ),
                const SizedBox(height: 8),
                Align(alignment: Alignment.centerLeft, child: actionBar),
              ],
            );
          }

          return Row(
            children: [
              if (leading != null) ...[leading!, const SizedBox(width: 10)],
              Expanded(child: titleBlock),
              if (actionBar != null) ...[
                const SizedBox(width: 12),
                Flexible(child: actionBar),
              ],
              if (trailing != null) ...[const SizedBox(width: 10), trailing!],
            ],
          );
        },
      ),
    );
  }
}
