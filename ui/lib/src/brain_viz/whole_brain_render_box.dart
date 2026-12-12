import 'dart:typed_data';

import 'package:flutter/rendering.dart';
import 'package:flutter/widgets.dart';

import '../theme/tokens/ui_tokens.dart';
import 'active_pulse_pool.dart';
import 'brain_viz_models.dart';
import 'brain_viz_theme.dart';
import 'whole_brain_painter.dart';

/// Mutable camera & frame state shared directly with [WholeBrainRenderObject]
/// so 60–120fps camera orbit, pan, zoom, and pulse ticks trigger `markNeedsPaint`
/// without rebuilding the widget tree.
class WholeBrainSceneController extends ChangeNotifier {
  WholeBrainSceneController({
    double initialYaw = 0.42,
    double initialPitch = -0.22,
    double initialZoom = 1.0,
  }) : _yaw = initialYaw,
       _pitch = initialPitch,
       _zoom = initialZoom.clamp(minZoom, maxZoom);

  static const double minZoom = 0.35;
  static const double maxZoom = 6.0;

  double _yaw;
  double _pitch;
  double _zoom;
  Offset _pan = Offset.zero;

  double get yaw => _yaw;
  double get pitch => _pitch;
  double get zoom => _zoom;
  Offset get pan => _pan;
  BrainSemanticZoomTier get semanticTier =>
      BrainSemanticZoomTier.fromZoom(_zoom);

  /// Updates camera orbit in `O(1)` and requests a repaint without clearing
  /// any in-flight pulses.
  void orbit({double deltaYaw = 0.0, double deltaPitch = 0.0}) {
    _yaw += deltaYaw;
    _pitch = (_pitch + deltaPitch).clamp(-1.35, 1.35);
    notifyListeners();
  }

  void panBy(Offset delta) {
    _pan += delta;
    notifyListeners();
  }

  void setZoom(double nextZoom) {
    final clamped = nextZoom.clamp(minZoom, maxZoom);
    if ((clamped - _zoom).abs() < 1e-4) return;
    _zoom = clamped;
    notifyListeners();
  }

  void zoomBy(double factor) => setZoom(_zoom * factor);

  void setPose({double? yaw, double? pitch, double? zoom, Offset? pan}) {
    if (yaw != null) _yaw = yaw;
    if (pitch != null) _pitch = pitch.clamp(-1.35, 1.35);
    if (zoom != null) _zoom = zoom.clamp(minZoom, maxZoom);
    if (pan != null) _pan = pan;
    notifyListeners();
  }

  void reset({double zoom = 1.0}) {
    _yaw = 0.42;
    _pitch = -0.22;
    _zoom = zoom.clamp(minZoom, maxZoom);
    _pan = Offset.zero;
    notifyListeners();
  }

  /// Triggers a repaint when physics positions or pulse advances update.
  void markFrameDirty() {
    notifyListeners();
  }
}

/// Leaf [RenderObjectWidget] mounting [WholeBrainRenderObject] for
/// zero-widget-rebuild 60–120fps 3D rendering.
class WholeBrainRenderBox extends LeafRenderObjectWidget {
  const WholeBrainRenderBox({
    super.key,
    required this.controller,
    required this.engine,
    required this.palette,
    required this.shaderMode,
    required this.nodes,
    required this.edges,
    required this.positions,
    required this.idToIndex,
    required this.pulsePool,
    required this.compact,
    this.selectedElementId,
    this.hoveredElementId,
    this.highlightedTraceId,
  });

  final WholeBrainSceneController controller;
  final WholeBrainRenderEngine engine;
  final BrainVizPalette palette;
  final IcBrainShaderMode shaderMode;
  final List<BrainVizNode> nodes;
  final List<BrainVizEdge> edges;
  final Float32List positions;
  final Map<String, int> idToIndex;
  final ActivePulsePool pulsePool;
  final bool compact;
  final String? selectedElementId;
  final String? hoveredElementId;
  final String? highlightedTraceId;

  @override
  RenderObject createRenderObject(BuildContext context) =>
      WholeBrainRenderObject(
        controller: controller,
        engine: engine,
        palette: palette,
        shaderMode: shaderMode,
        nodes: nodes,
        edges: edges,
        positions: positions,
        idToIndex: idToIndex,
        pulsePool: pulsePool,
        compact: compact,
        selectedElementId: selectedElementId,
        hoveredElementId: hoveredElementId,
        highlightedTraceId: highlightedTraceId,
      );

  @override
  void updateRenderObject(
    BuildContext context,
    WholeBrainRenderObject renderObject,
  ) {
    renderObject
      ..controller = controller
      ..palette = palette
      ..shaderMode = shaderMode
      ..nodes = nodes
      ..edges = edges
      ..positions = positions
      ..idToIndex = idToIndex
      ..pulsePool = pulsePool
      ..compact = compact
      ..selectedElementId = selectedElementId
      ..hoveredElementId = hoveredElementId
      ..highlightedTraceId = highlightedTraceId;
  }
}

/// Custom [RenderBox] driving [WholeBrainRenderEngine] directly from
/// [WholeBrainSceneController] notifications.
class WholeBrainRenderObject extends RenderBox {
  WholeBrainRenderObject({
    required WholeBrainSceneController controller,
    required this.engine,
    required BrainVizPalette palette,
    required IcBrainShaderMode shaderMode,
    required List<BrainVizNode> nodes,
    required List<BrainVizEdge> edges,
    required Float32List positions,
    required Map<String, int> idToIndex,
    required ActivePulsePool pulsePool,
    required bool compact,
    String? selectedElementId,
    String? hoveredElementId,
    String? highlightedTraceId,
  }) {
    _controller = controller;
    _palette = palette;
    _shaderMode = shaderMode;
    _nodes = nodes;
    _edges = edges;
    _positions = positions;
    _idToIndex = idToIndex;
    _pulsePool = pulsePool;
    _compact = compact;
    _selectedElementId = selectedElementId;
    _hoveredElementId = hoveredElementId;
    _highlightedTraceId = highlightedTraceId;
  }

  final WholeBrainRenderEngine engine;
  late WholeBrainSceneController _controller;
  late BrainVizPalette _palette;
  late IcBrainShaderMode _shaderMode;
  late List<BrainVizNode> _nodes;
  late List<BrainVizEdge> _edges;
  late Float32List _positions;
  late Map<String, int> _idToIndex;
  late ActivePulsePool _pulsePool;
  late bool _compact;
  String? _selectedElementId;
  String? _hoveredElementId;
  String? _highlightedTraceId;

  set controller(WholeBrainSceneController value) {
    if (identical(_controller, value)) return;
    if (attached) _controller.removeListener(markNeedsPaint);
    _controller = value;
    if (attached) _controller.addListener(markNeedsPaint);
    markNeedsPaint();
  }

  set palette(BrainVizPalette value) {
    if (_palette == value) return;
    _palette = value;
    markNeedsPaint();
  }

  set shaderMode(IcBrainShaderMode value) {
    if (_shaderMode == value) return;
    _shaderMode = value;
    markNeedsPaint();
  }

  set nodes(List<BrainVizNode> value) {
    if (identical(_nodes, value)) return;
    _nodes = value;
    markNeedsPaint();
  }

  set edges(List<BrainVizEdge> value) {
    if (identical(_edges, value)) return;
    _edges = value;
    markNeedsPaint();
  }

  set positions(Float32List value) {
    _positions = value;
    markNeedsPaint();
  }

  set idToIndex(Map<String, int> value) {
    if (identical(_idToIndex, value)) return;
    _idToIndex = value;
    markNeedsPaint();
  }

  set pulsePool(ActivePulsePool value) {
    if (identical(_pulsePool, value)) return;
    _pulsePool = value;
    markNeedsPaint();
  }

  set compact(bool value) {
    if (_compact == value) return;
    _compact = value;
    markNeedsPaint();
  }

  set selectedElementId(String? value) {
    if (_selectedElementId == value) return;
    _selectedElementId = value;
    markNeedsPaint();
  }

  set hoveredElementId(String? value) {
    if (_hoveredElementId == value) return;
    _hoveredElementId = value;
    markNeedsPaint();
  }

  set highlightedTraceId(String? value) {
    if (_highlightedTraceId == value) return;
    _highlightedTraceId = value;
    markNeedsPaint();
  }

  @override
  void attach(PipelineOwner owner) {
    super.attach(owner);
    _controller.addListener(markNeedsPaint);
  }

  @override
  void detach() {
    _controller.removeListener(markNeedsPaint);
    super.detach();
  }

  @override
  bool get isRepaintBoundary => true;

  @override
  bool hitTestSelf(Offset position) => true;

  @override
  void performLayout() {
    size = constraints.biggest;
  }

  @override
  void paint(PaintingContext context, Offset offset) {
    final canvas = context.canvas;
    canvas.save();
    canvas.translate(offset.dx, offset.dy);
    canvas.clipRect(Offset.zero & size);
    engine.paint(
      canvas: canvas,
      size: size,
      palette: _palette,
      shaderMode: _shaderMode,
      nodes: _nodes,
      edges: _edges,
      positions: _positions,
      idToIndex: _idToIndex,
      pulsePool: _pulsePool,
      yaw: _controller.yaw,
      pitch: _controller.pitch,
      zoom: _controller.zoom,
      pan: _controller.pan,
      compact: _compact,
      selectedElementId: _selectedElementId,
      hoveredElementId: _hoveredElementId,
      highlightedTraceId: _highlightedTraceId,
    );
    canvas.restore();
  }
}
