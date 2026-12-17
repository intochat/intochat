import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../wire/wire.dart';
import '../actions/button_nodes.dart';
import '../core/node_common.dart';
import '../core/node_renderer.dart';
import '../node_context.dart';

part 'toolbar_flex_row.dart';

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

// --- src/nodes/divider.dart ---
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

// --- src/nodes/grid.dart ---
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

// --- src/nodes/column.dart ---
bool _isIntrinsicWidthControl(Node node) =>
    node is ButtonNode || node is TagPillNode || node is BadgeNode;

/// Children top to bottom (`VStack` / `Column`).
///
/// Extent encoding (`node.extents[i]`):
/// - `> 1`: fixed pixel height `SizedBox(height: extent)`.
/// - `0 < extent <= 1`: proportional vertical `Expanded` when height is bounded.
/// - `-1`: explicit full-width stretch (`SizedBox(width: double.infinity)`).
/// - `-2`: horizontal center alignment.
/// - `-3`: horizontal end alignment.
/// - `-4`: horizontal start alignment.
/// - Unannotated buttons, pills, and badges size to their content (`centerStart`)
///   instead of stretching into full-window bars; cards/surfaces/inputs stretch.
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

// --- src/nodes/row.dart ---
bool _isInlineControl(Node n) =>
    n is BadgeNode ||
    n is TagPillNode ||
    n is ButtonNode ||
    n is IconButtonNode;

bool _isCenterAlignedRowChild(Node n) =>
    _isInlineControl(n) ||
    n is HeadingNode ||
    n is TextNode ||
    n is SpacerNode ||
    n is FieldNode;

bool _isFlexSpacer(Node n) => n is SpacerNode && n.size <= 0;

/// Children left to right (`HStack` / `HeaderBar` / `Row`).
///
/// Layout rules (WinUI / CSS flex parity):
/// - Pure button/pill/badge/switch rows wrap cleanly on narrow viewports.
/// - `Spacer(size <= 0)` (`FlexSpacer()`) expands to push trailing items right.
/// - `extents[i] > 1`: fixed pixel width `SizedBox(width: extent)`.
/// - `0 < extents[i] <= 1`: proportional flex `Expanded(flex: ...)`.
/// - Unannotated children size to their natural content (`Auto`), never stretched
///   into equal-width columns; text/headings shrink gracefully with `Flexible`
///   when space is tight so rows never overflow.
Widget renderRow(RowNode node, NodeContext ctx) {
  final extents = node.extents ?? const <double>[];
  final gap = node.gap.clamp(0.0, 128.0);
  final pad = EdgeInsets.all(node.padding.clamp(0.0, 128.0));

  if (node.children.isEmpty) {
    return Padding(padding: pad, child: const SizedBox.shrink());
  }

  final hasExplicitExtents = extents.any((e) => e > 0);
  final hasFlexSpacer = node.children.any(_isFlexSpacer);

  // Pure inline chip/button/toggle row without flex spacers wraps naturally.
  if (!hasExplicitExtents &&
      !hasFlexSpacer &&
      node.children.every(_isInlineControl)) {
    final children = renderAll(node.children, ctx);
    return Padding(
      padding: pad,
      child: Wrap(
        spacing: gap,
        runSpacing: math.min(gap, 8.0),
        crossAxisAlignment: WrapCrossAlignment.center,
        children: children,
      ),
    );
  }

  final renderedChildren = renderAll(node.children, ctx);

  double? fixedWidth(int i) => switch (extents.elementAtOrNull(i)) {
    final extent? when extent > 1 => extent,
    _ => null,
  };

  int? flexWeight(int i) => switch (extents.elementAtOrNull(i)) {
    final extent? when extent > 0 && extent <= 1 => math.max(
      1,
      (extent * 100).round(),
    ),
    _ => null,
  };

  return Padding(
    padding: pad,
    child: LayoutBuilder(
      builder: (context, constraints) {
        final boundedWidth = constraints.hasBoundedWidth;
        final stretchHeight =
            constraints.hasBoundedHeight &&
            node.children.any(NodeRenderer.fills);
        final centerCross =
            !stretchHeight && node.children.every(_isCenterAlignedRowChild);

        Widget wrapVertical(int i, Widget child) =>
            stretchHeight && !NodeRenderer.fills(node.children[i])
            ? SingleChildScrollView(primary: false, child: child)
            : child;

        final hasExplicitFlex = [
          for (var i = 0; i < node.children.length; i++) flexWeight(i),
        ].any((f) => f != null);
        final hasExpandingField =
            boundedWidth &&
            !hasFlexSpacer &&
            !hasExplicitFlex &&
            node.children.any((c) => c is FieldNode);
        final hasAnyExpanded =
            boundedWidth &&
            (hasFlexSpacer || hasExplicitFlex || hasExpandingField);

        // When every child in a bounded Row is a card/surface/stat without
        // explicit extents (e.g. side-by-side equal cards `HStack(CardA, CardB)`),
        // distribute equally so multi-card rows fill width cleanly.
        final allBlockCards =
            boundedWidth &&
            !hasAnyExpanded &&
            !hasExplicitExtents &&
            node.children.length > 1 &&
            node.children.every(
              (c) =>
                  c is CardNode ||
                  c is SurfaceNode ||
                  c is StatCardNode ||
                  c is MetricTileNode ||
                  c is ChartNode ||
                  c is DataTableNode,
            );

        if (allBlockCards) {
          final minCardsWidth =
              gap * (node.children.length - 1) + node.children.length * 180.0;
          if (constraints.maxWidth < minCardsWidth) {
            return Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: gap,
              children: renderedChildren,
            );
          }
          return Row(
            crossAxisAlignment: stretchHeight
                ? CrossAxisAlignment.stretch
                : CrossAxisAlignment.start,
            spacing: gap,
            children: [
              for (var i = 0; i < renderedChildren.length; i++)
                Expanded(child: wrapVertical(i, renderedChildren[i])),
            ],
          );
        }

        final actionRowIndices = <int>{
          for (var i = 0; i < node.children.length; i++)
            if (node.children[i] is ActionRowNode) i,
        };
        final hasActionRowChild = actionRowIndices.isNotEmpty;

        if (boundedWidth &&
            hasActionRowChild &&
            !hasExplicitFlex &&
            !hasExpandingField &&
            !stretchHeight) {
          final spacerIndices = <int>{
            for (var i = 0; i < node.children.length; i++)
              if (_isFlexSpacer(node.children[i])) i,
          };
          final boundedChildren = <Widget>[];
          for (var i = 0; i < node.children.length; i++) {
            final childNode = node.children[i];
            if (_isFlexSpacer(childNode)) {
              boundedChildren.add(const SizedBox.shrink());
            } else if (childNode is SpacerNode) {
              boundedChildren.add(
                SizedBox(width: childNode.size.clamp(0.0, 256.0)),
              );
            } else if (fixedWidth(i) case final fw?) {
              boundedChildren.add(
                SizedBox(
                  width: fw,
                  child: wrapVertical(i, renderedChildren[i]),
                ),
              );
            } else {
              boundedChildren.add(wrapVertical(i, renderedChildren[i]));
            }
          }
          return _BoundedActionToolbarRow(
            viewportWidth: constraints.maxWidth,
            gap: gap,
            centerCross: centerCross,
            spacerIndices: spacerIndices,
            actionRowIndices: actionRowIndices,
            children: boundedChildren,
          );
        }

        final canScrollFlexSpacerRow =
            boundedWidth &&
            hasFlexSpacer &&
            !hasExplicitFlex &&
            !hasExpandingField &&
            !stretchHeight &&
            !hasActionRowChild;

        final rowChildren = <Widget>[];
        for (var i = 0; i < node.children.length; i++) {
          final childNode = node.children[i];
          if (_isFlexSpacer(childNode)) {
            rowChildren.add(
              boundedWidth && !canScrollFlexSpacerRow
                  ? const Spacer()
                  : (canScrollFlexSpacerRow
                        ? const Expanded(child: SizedBox.shrink())
                        : SizedBox(width: math.max(8, gap))),
            );
            continue;
          }
          if (childNode is SpacerNode) {
            rowChildren.add(SizedBox(width: childNode.size.clamp(0.0, 256.0)));
            continue;
          }

          final w = wrapVertical(i, renderedChildren[i]);
          if (fixedWidth(i) case final fw?) {
            rowChildren.add(SizedBox(width: fw, child: w));
          } else if (boundedWidth && flexWeight(i) != null) {
            rowChildren.add(Expanded(flex: flexWeight(i)!, child: w));
          } else if (boundedWidth &&
              !canScrollFlexSpacerRow &&
              (childNode is HeadingNode ||
                  childNode is TextNode ||
                  childNode is TabStripViewNode)) {
            rowChildren.add(Flexible(fit: FlexFit.loose, child: w));
          } else if (hasExpandingField && childNode is FieldNode) {
            rowChildren.add(Expanded(child: w));
          } else {
            rowChildren.add(w);
          }
        }

        final builtRow = Row(
          mainAxisSize: boundedWidth && hasAnyExpanded
              ? MainAxisSize.max
              : MainAxisSize.min,
          crossAxisAlignment: stretchHeight
              ? CrossAxisAlignment.stretch
              : (centerCross
                    ? CrossAxisAlignment.center
                    : CrossAxisAlignment.start),
          spacing: gap,
          children: rowChildren,
        );

        if (canScrollFlexSpacerRow) {
          final spacerIndices = <int>{
            for (var i = 0; i < node.children.length; i++)
              if (_isFlexSpacer(node.children[i])) i,
          };
          final naturalChildren = <Widget>[];
          for (var i = 0; i < node.children.length; i++) {
            final childNode = node.children[i];
            if (_isFlexSpacer(childNode)) {
              naturalChildren.add(const SizedBox.shrink());
            } else if (childNode is SpacerNode) {
              naturalChildren.add(
                SizedBox(width: childNode.size.clamp(0.0, 256.0)),
              );
            } else if (fixedWidth(i) case final fw?) {
              naturalChildren.add(
                SizedBox(
                  width: fw,
                  child: wrapVertical(i, renderedChildren[i]),
                ),
              );
            } else {
              naturalChildren.add(wrapVertical(i, renderedChildren[i]));
            }
          }
          return SingleChildScrollView(
            primary: false,
            scrollDirection: Axis.horizontal,
            child: _FlexSpacerToolbarRow(
              viewportWidth: constraints.maxWidth,
              gap: gap,
              centerCross: centerCross,
              spacerIndices: spacerIndices,
              children: naturalChildren,
            ),
          );
        }

        if (!boundedWidth || hasAnyExpanded) {
          return builtRow;
        }

        return SingleChildScrollView(
          primary: false,
          scrollDirection: Axis.horizontal,
          child: ConstrainedBox(
            constraints: const BoxConstraints(minWidth: 0),
            child: builtRow,
          ),
        );
      },
    ),
  );
}
