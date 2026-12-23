import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../core/node_parsers.dart';
import '../actions/button_nodes.dart';
import '../core/node_common.dart';
import '../core/node_renderer.dart';
import '../node_context.dart';

part 'toolbar_flex_row.dart';
part 'row_node.dart';

Widget renderActionRow(ActionRowNode node, NodeContext ctx) {
  final inner = ctx.deeper();
  final gap = switch (parseActionRowGap(node.gap)) {
    WireActionRowGap.xs => 4.0,
    WireActionRowGap.md => 12.0,
    WireActionRowGap.sm => 8.0,
  };
  final alignment = switch (parseActionRowAlignment(node.alignment)) {
    WireActionRowAlignment.end => MainAxisAlignment.end,
    WireActionRowAlignment.spaceBetween => MainAxisAlignment.spaceBetween,
    WireActionRowAlignment.start => MainAxisAlignment.start,
  };

  return Builder(
    builder: (context) {
      final items = <UiOverflowActionItem>[];
      for (final action in node.actions) {
        if (action is ButtonNode) {
          final interactive = action.enabled && inner.interactive;
          final rendered = NodeRenderer.renderUnclippedButton(action, inner);
          items.add(
            UiOverflowActionItem(
              widget: rendered,
              label: action.label,
              iconName: action.icon,
              isDanger: isDangerButtonWire(
                action.tone,
                action.style,
                action.variant,
              ),
              enabled: interactive,
              compact: action.small,
              onPressed: interactive
                  ? () => pressCommand(
                      action.key,
                      action.command,
                      inner,
                      context,
                      intent: action.intent,
                    )
                  : null,
            ),
          );
          continue;
        }
        final rendered = NodeRenderer.render(action, inner);
        items.add(switch (action) {
          TagPillNode(:final label, :final icon) => UiOverflowActionItem(
            widget: rendered,
            label: label,
            iconName: icon,
            compact: true,
          ),
          BadgeNode(:final label, :final icon) => UiOverflowActionItem(
            widget: rendered,
            label: label,
            iconName: icon,
            compact: true,
          ),
          MasteryBadgeNode(:final label) => UiOverflowActionItem(
            widget: rendered,
            label: label,
            compact: true,
            minWidth: 164.0,
          ),
          IconButtonNode(
            :final tooltip,
            :final icon,
            :final command,
            :final intent,
            :final enabled,
            :final automationName,
            :final key,
          ) =>
            UiOverflowActionItem(
              widget: rendered,
              label: tooltip.isNotEmpty
                  ? tooltip
                  : (automationName.isNotEmpty ? automationName : key),
              iconName: icon,
              isIconOnly: true,
              enabled: enabled && inner.interactive,
              onPressed: (enabled && inner.interactive)
                  ? () => pressCommand(
                      key,
                      command,
                      inner,
                      context,
                      intent: intent,
                    )
                  : null,
            ),
          TextNode(:final value) => UiOverflowActionItem(
            widget: rendered,
            label: value,
            compact: true,
          ),
          HeadingNode(:final value) => UiOverflowActionItem(
            widget: rendered,
            label: value,
          ),
          _ => UiOverflowActionItem(widget: rendered, minWidth: 96.0),
        });
      }
      return UiOverflowSafeActionRow(
        actions: [for (final item in items) item.widget],
        items: items,
        maxVisible: node.maxVisible,
        overflowLabel: node.overflowLabel,
        gap: gap,
        alignment: alignment,
        automationName: node.automationName,
      );
    },
  );
}

Widget renderSpacer(SpacerNode node, NodeContext ctx) =>
    SizedBox.square(dimension: node.size.clamp(0, 512));

Widget renderDivider(DividerNode node, NodeContext ctx) => Builder(
  builder: (context) {
    final c = UiColors.of(context);
    final line = Container(height: 1, color: c.hairline);
    final label = node.label ?? '';
    if (label.isEmpty) return line;
    return Row(
      children: [
        Expanded(child: line),
        const SizedBox(width: 14),
        Flexible(
          child: Text(
            label,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: UiType.of(context).bodyMuted.copyWith(fontSize: 13),
          ),
        ),
        const SizedBox(width: 14),
        Expanded(child: line),
      ],
    );
  },
);

const double kCompactGridBreakpoint = 640;
const double _kSingleColumnGridBreakpoint = 400;

Widget renderGrid(GridNode node, NodeContext ctx) {
  final children = renderAll(node.children, ctx);
  final requestedColumns = node.columns.clamp(1, 12);
  final gap = node.gap.clamp(0.0, 128.0);
  return LayoutBuilder(
    builder: (context, constraints) {
      if (!constraints.hasBoundedWidth) {
        return Wrap(
          spacing: gap,
          runSpacing: gap,
          children: [
            for (final child in children) SizedBox(width: 240, child: child),
          ],
        );
      }

      final maxW = math.max(0.0, constraints.maxWidth);
      final effectiveColumns = switch (maxW) {
        < _kSingleColumnGridBreakpoint => 1,
        < kCompactGridBreakpoint => math.min(requestedColumns, 2),
        _ => requestedColumns,
      };
      final rawWidth = (maxW - gap * (effectiveColumns - 1)) / effectiveColumns;
      final width = math.max(0.0, rawWidth);

      return Wrap(
        spacing: gap,
        runSpacing: gap,
        children: [
          for (final child in children) SizedBox(width: width, child: child),
        ],
      );
    },
  );
}

bool _isIntrinsicWidthControl(Node node) =>
    node is ButtonNode || node is TagPillNode || node is BadgeNode;

Widget renderColumn(ColumnNode node, NodeContext ctx) {
  final children = renderAll(node.children, ctx);
  final extents = node.extents ?? const <double>[];
  final pad = EdgeInsets.all(node.padding.clamp(0.0, 128.0));
  final gap = node.gap.clamp(0.0, 128.0);

  return Padding(
    padding: pad,
    child: LayoutBuilder(
      builder: (context, constraints) {
        final boundedHeight =
            constraints.hasBoundedHeight && constraints.maxHeight.isFinite;
        final hasExplicitFlex = extents.any((e) => e > 0 && e <= 1);
        int? autoFillIdx;
        if (boundedHeight &&
            constraints.maxHeight >= 220 &&
            !hasExplicitFlex &&
            node.children.length <= 4) {
          for (var i = 0; i < node.children.length; i++) {
            if (NodeRenderer.fills(node.children[i])) {
              if (autoFillIdx == null && extents.elementAtOrNull(i) == null) {
                autoFillIdx = i;
              } else {
                autoFillIdx = null;
                break;
              }
            }
          }
        }
        final hasVerticalFlex =
            boundedHeight && (hasExplicitFlex || autoFillIdx != null);

        Widget wrapChild(int i) {
          final child = children[i];
          final rawNode = node.children[i];
          final ext = extents.elementAtOrNull(i);

          if (autoFillIdx == i) {
            return Expanded(child: child);
          }

          if (ext != null) {
            if (ext > 1) {
              return SizedBox(height: ext, child: child);
            }
            if (ext > 0 && ext <= 1) {
              return boundedHeight
                  ? Expanded(
                      flex: math.max(1, (ext * 100).round()),
                      child: child,
                    )
                  : child;
            }
            if (ext == -1) {
              return SizedBox(width: double.infinity, child: child);
            }
            if (ext == -2) {
              return Align(alignment: Alignment.center, child: child);
            }
            if (ext == -3) {
              return Align(
                alignment: AlignmentDirectional.centerEnd,
                child: child,
              );
            }
            if (ext == -4) {
              return Align(
                alignment: AlignmentDirectional.centerStart,
                child: child,
              );
            }
          }

          if (_isIntrinsicWidthControl(rawNode)) {
            return Align(
              alignment: AlignmentDirectional.centerStart,
              child: child,
            );
          }

          return child;
        }

        return Column(
          mainAxisSize: hasVerticalFlex ? MainAxisSize.max : MainAxisSize.min,
          crossAxisAlignment: constraints.hasBoundedWidth
              ? CrossAxisAlignment.stretch
              : CrossAxisAlignment.start,
          spacing: gap,
          children: [for (var i = 0; i < children.length; i++) wrapChild(i)],
        );
      },
    ),
  );
}
