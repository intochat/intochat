part of 'stack_and_grid_nodes.dart';

class _FlexSpacerToolbarRow extends MultiChildRenderObjectWidget {
  const _FlexSpacerToolbarRow({
    required this.viewportWidth,
    required this.gap,
    required this.centerCross,
    required this.spacerIndices,
    required super.children,
  });

  final double viewportWidth;
  final double gap;
  final bool centerCross;
  final Set<int> spacerIndices;

  @override
  RenderObject createRenderObject(BuildContext context) =>
      _RenderFlexSpacerToolbarRow(
        viewportWidth,
        gap,
        centerCross,
        spacerIndices,
      );

  @override
  void updateRenderObject(
    BuildContext context,
    covariant _RenderFlexSpacerToolbarRow renderObject,
  ) {
    renderObject
      ..viewportWidth = viewportWidth
      ..gap = gap
      ..centerCross = centerCross
      ..spacerIndices = spacerIndices;
  }
}

class _ToolbarRowParentData extends ContainerBoxParentData<RenderBox> {}

class _RenderFlexSpacerToolbarRow extends RenderBox
    with
        ContainerRenderObjectMixin<RenderBox, _ToolbarRowParentData>,
        RenderBoxContainerDefaultsMixin<RenderBox, _ToolbarRowParentData> {
  _RenderFlexSpacerToolbarRow(
    this._viewportWidth,
    this._gap,
    this._centerCross,
    this._spacerIndices,
  );

  double _viewportWidth, _gap;
  bool _centerCross;
  Set<int> _spacerIndices;

  set viewportWidth(double v) {
    if (_viewportWidth != v) {
      _viewportWidth = v;
      markNeedsLayout();
    }
  }

  set gap(double v) {
    if (_gap != v) {
      _gap = v;
      markNeedsLayout();
    }
  }

  set centerCross(bool v) {
    if (_centerCross != v) {
      _centerCross = v;
      markNeedsLayout();
    }
  }

  set spacerIndices(Set<int> v) {
    _spacerIndices = v;
    markNeedsLayout();
  }

  @override
  void setupParentData(RenderBox child) {
    if (child.parentData is! _ToolbarRowParentData) {
      child.parentData = _ToolbarRowParentData();
    }
  }

  @override
  void performLayout() {
    final childConstraints = BoxConstraints(maxHeight: constraints.maxHeight);
    var naturalWidth = 0.0;
    var maxHeight = 0.0;
    var spacerCount = 0;
    var index = 0;
    RenderBox? child = firstChild;
    while (child != null) {
      child.layout(childConstraints, parentUsesSize: true);
      if (_spacerIndices.contains(index)) {
        spacerCount++;
      } else {
        naturalWidth += child.size.width;
      }
      if (child.size.height > maxHeight) maxHeight = child.size.height;
      child = (child.parentData! as _ToolbarRowParentData).nextSibling;
      index++;
    }
    final totalGaps = index > 1 ? _gap * (index - 1) : 0.0;
    final totalNatural = naturalWidth + totalGaps;
    final extra = math.max(0.0, _viewportWidth - totalNatural);
    final perSpacer = spacerCount > 0 ? extra / spacerCount : 0.0;
    final totalWidth = math.max(_viewportWidth, totalNatural);

    var dx = 0.0;
    index = 0;
    child = firstChild;
    while (child != null) {
      final pd = child.parentData! as _ToolbarRowParentData;
      final w = _spacerIndices.contains(index) ? perSpacer : child.size.width;
      final dy = _centerCross ? (maxHeight - child.size.height) / 2.0 : 0.0;
      pd.offset = Offset(dx, math.max(0.0, dy));
      dx += w + (pd.nextSibling != null ? _gap : 0.0);
      child = pd.nextSibling;
      index++;
    }
    size = constraints.constrain(Size(totalWidth, maxHeight));
  }

  @override
  void paint(PaintingContext context, Offset offset) =>
      defaultPaint(context, offset);

  @override
  bool hitTestChildren(BoxHitTestResult result, {required Offset position}) =>
      defaultHitTestChildren(result, position: position);
}

/// Bounded toolbar row that lays out non-action-row siblings first within a
/// capped budget and then grants all remaining width as a finite [maxWidth]
/// constraint to [ActionRowNode] children so [UiOverflowSafeActionRow]
/// collapses trailing actions into `"More"` cleanly on narrow viewports.
class _BoundedActionToolbarRow extends MultiChildRenderObjectWidget {
  const _BoundedActionToolbarRow({
    required this.viewportWidth,
    required this.gap,
    required this.centerCross,
    required this.spacerIndices,
    required this.actionRowIndices,
    required super.children,
  });

  final double viewportWidth;
  final double gap;
  final bool centerCross;
  final Set<int> spacerIndices;
  final Set<int> actionRowIndices;

  @override
  RenderObject createRenderObject(BuildContext context) =>
      _RenderBoundedActionToolbarRow(
        viewportWidth,
        gap,
        centerCross,
        spacerIndices,
        actionRowIndices,
      );

  @override
  void updateRenderObject(
    BuildContext context,
    covariant _RenderBoundedActionToolbarRow renderObject,
  ) {
    renderObject
      ..viewportWidth = viewportWidth
      ..gap = gap
      ..centerCross = centerCross
      ..spacerIndices = spacerIndices
      ..actionRowIndices = actionRowIndices;
  }
}

class _RenderBoundedActionToolbarRow extends RenderBox
    with
        ContainerRenderObjectMixin<RenderBox, _ToolbarRowParentData>,
        RenderBoxContainerDefaultsMixin<RenderBox, _ToolbarRowParentData> {
  _RenderBoundedActionToolbarRow(
    this._viewportWidth,
    this._gap,
    this._centerCross,
    this._spacerIndices,
    this._actionRowIndices,
  );

  double _viewportWidth, _gap;
  bool _centerCross;
  Set<int> _spacerIndices;
  Set<int> _actionRowIndices;

  set viewportWidth(double v) {
    if (_viewportWidth != v) {
      _viewportWidth = v;
      markNeedsLayout();
    }
  }

  set gap(double v) {
    if (_gap != v) {
      _gap = v;
      markNeedsLayout();
    }
  }

  set centerCross(bool v) {
    if (_centerCross != v) {
      _centerCross = v;
      markNeedsLayout();
    }
  }

  set spacerIndices(Set<int> v) {
    _spacerIndices = v;
    markNeedsLayout();
  }

  set actionRowIndices(Set<int> v) {
    _actionRowIndices = v;
    markNeedsLayout();
  }

  @override
  void setupParentData(RenderBox child) {
    if (child.parentData is! _ToolbarRowParentData) {
      child.parentData = _ToolbarRowParentData();
    }
  }

  @override
  void performLayout() {
    var count = 0;
    var otherCount = 0;
    var actionCount = 0;
    var spacerCount = 0;
    RenderBox? child = firstChild;
    while (child != null) {
      if (_spacerIndices.contains(count)) {
        spacerCount++;
      } else if (_actionRowIndices.contains(count)) {
        actionCount++;
      } else {
        otherCount++;
      }
      child = (child.parentData! as _ToolbarRowParentData).nextSibling;
      count++;
    }

    final totalGaps = count > 1 ? _gap * (count - 1) : 0.0;
    final usableWidth = math.max(0.0, _viewportWidth - totalGaps);
    final minActionReservation = actionCount > 0 && otherCount > 0
        ? math.min(usableWidth * 0.55, 148.0 * actionCount)
        : 0.0;

    var remainingOtherBudget = math.max(
      0.0,
      usableWidth - minActionReservation,
    );
    var usedOtherWidth = 0.0;
    var maxHeight = 0.0;

    // 1. Lay out non-spacer, non-actionRow siblings within their budget.
    var index = 0;
    child = firstChild;
    while (child != null) {
      if (_spacerIndices.contains(index)) {
        child.layout(
          BoxConstraints(maxWidth: 0, maxHeight: constraints.maxHeight),
          parentUsesSize: true,
        );
      } else if (!_actionRowIndices.contains(index)) {
        child.layout(
          BoxConstraints(
            maxWidth: remainingOtherBudget,
            maxHeight: constraints.maxHeight,
          ),
          parentUsesSize: true,
        );
        usedOtherWidth += child.size.width;
        remainingOtherBudget = math.max(
          0.0,
          remainingOtherBudget - child.size.width,
        );
        if (child.size.height > maxHeight) maxHeight = child.size.height;
      }
      child = (child.parentData! as _ToolbarRowParentData).nextSibling;
      index++;
    }

    // 2. Lay out ActionRow children with explicit bounded remaining width so
    //    UiOverflowSafeActionRow collapses trailing items into "More" cleanly.
    final remainingForActions = math.max(0.0, usableWidth - usedOtherWidth);
    final perActionMaxWidth = actionCount > 0
        ? remainingForActions / actionCount
        : remainingForActions;

    var usedActionWidth = 0.0;
    index = 0;
    child = firstChild;
    while (child != null) {
      if (_actionRowIndices.contains(index)) {
        child.layout(
          BoxConstraints(
            maxWidth: perActionMaxWidth,
            maxHeight: constraints.maxHeight,
          ),
          parentUsesSize: true,
        );
        usedActionWidth += child.size.width;
        if (child.size.height > maxHeight) maxHeight = child.size.height;
      }
      child = (child.parentData! as _ToolbarRowParentData).nextSibling;
      index++;
    }

    final totalNatural = usedOtherWidth + usedActionWidth + totalGaps;
    final extra = math.max(0.0, _viewportWidth - totalNatural);
    final perSpacer = spacerCount > 0 ? extra / spacerCount : 0.0;
    final totalWidth = spacerCount > 0
        ? math.max(_viewportWidth, totalNatural)
        : math.min(_viewportWidth, totalNatural);

    var dx = 0.0;
    index = 0;
    child = firstChild;
    while (child != null) {
      final pd = child.parentData! as _ToolbarRowParentData;
      final w = _spacerIndices.contains(index) ? perSpacer : child.size.width;
      final dy = _centerCross ? (maxHeight - child.size.height) / 2.0 : 0.0;
      pd.offset = Offset(dx, math.max(0.0, dy));
      dx += w + (pd.nextSibling != null ? _gap : 0.0);
      child = pd.nextSibling;
      index++;
    }
    size = constraints.constrain(Size(totalWidth, maxHeight));
  }

  @override
  void paint(PaintingContext context, Offset offset) =>
      defaultPaint(context, offset);

  @override
  bool hitTestChildren(BoxHitTestResult result, {required Offset position}) =>
      defaultHitTestChildren(result, position: position);
}
