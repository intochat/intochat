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

