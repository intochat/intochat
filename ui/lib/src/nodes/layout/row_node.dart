part of 'stack_and_grid_nodes.dart';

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

Widget renderRow(RowNode node, NodeContext ctx) {
  final extents = node.extents ?? const <double>[];
  final gap = node.gap.clamp(0.0, 128.0);
  final pad = EdgeInsets.all(node.padding.clamp(0.0, 128.0));

  if (node.children.isEmpty) {
    return Padding(padding: pad, child: const SizedBox.shrink());
  }

  final hasExplicitExtents = extents.any((e) => e > 0);
  final hasFlexSpacer = node.children.any(_isFlexSpacer);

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
