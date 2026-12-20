import 'dart:math' as math;
import 'dart:typed_data';
import 'dart:ui' as ui;

import 'package:flutter/widgets.dart';

import '../theme/colors/ui_colors.dart';
import '../theme/tokens/ui_tokens.dart';
import '../theme/mix/ui_theme.dart';
import 'active_pulse_pool.dart';
import 'brain_viz_models.dart';
import 'brain_viz_theme.dart';

part 'whole_brain_painter_paint.dart';
part 'whole_brain_painter_edges.dart';
part 'whole_brain_painter_pulses.dart';
part 'whole_brain_painter_nodes.dart';

@immutable
class BrainHitResult {
  const BrainHitResult({
    required this.elementId,
    required this.elementKind,
    this.traceId = '',
    this.node,
    this.edge,
  });

  final String elementId;
  final String elementKind;
  final String traceId;
  final BrainVizNode? node;
  final BrainVizEdge? edge;
}

class WholeBrainRenderEngine {
  static const int _cometSegments = 8;
  static const int _maxLabelsPerFrame = 42;
  static const int _maxLabelCacheEntries = 512;

  final Matrix4 _vpMatrix = Matrix4.identity();
  final Matrix4 _viewMatrix = Matrix4.identity();
  final Matrix4 _projMatrix = Matrix4.identity();
  final Matrix4 _screenMatrix = Matrix4.identity();

  int _nodeCapacity = 0;
  Float32List _screenX = Float32List(0);
  Float32List _screenY = Float32List(0);
  Float32List _screenZ = Float32List(0);
  Float32List _screenScale = Float32List(0);
  Uint8List _nodeVisible = Uint8List(0);
  Int32List _sortIndices = Int32List(0);

  Float32List _dimEdgeLines = Float32List(1024 * 4);
  Float32List _activeEdgeLines = Float32List(1024 * 4);
  Float32List _highlightEdgeLines = Float32List(512 * 4);
  Float32List _inhibitEdgeLines = Float32List(256 * 4);

  Float32List _dustPoints = Float32List(4096 * 2);
  Float32List _glowPoints = Float32List(4096 * 2);

  Float32List _cometTriVerts = Float32List(
    ActivePulsePool.defaultCapacity * _cometSegments * 6 * 2,
  );
  Int32List _cometTriColors = Int32List(
    ActivePulsePool.defaultCapacity * _cometSegments * 6,
  );
  final List<Float32List> _pulseHeadByKind = List.generate(
    BrainActivityKind.values.length,
    (_) => Float32List(512 * 2),
  );
  final Int32List _pulseHeadCounts = Int32List(BrainActivityKind.values.length);

  final Float32List _hitPulseX = Float32List(ActivePulsePool.defaultCapacity);
  final Float32List _hitPulseY = Float32List(ActivePulsePool.defaultCapacity);
  final Int32List _hitPulseSlot = Int32List(ActivePulsePool.defaultCapacity);
  int _hitPulseCount = 0;

  final Paint _linePaint = Paint()
    ..style = PaintingStyle.stroke
    ..strokeCap = StrokeCap.round;
  final Paint _pointPaint = Paint()
    ..style = PaintingStyle.stroke
    ..strokeCap = StrokeCap.round;
  final Paint _fillPaint = Paint()..style = PaintingStyle.fill;
  final Paint _vertexPaint = Paint()..style = PaintingStyle.fill;
  final Paint _ringPaint = Paint()..style = PaintingStyle.stroke;

  final Map<String, TextPainter> _labelCache = {};
  final List<Rect> _occupiedLabelRects = [];

  List<BrainVizNode> _lastNodes = const [];
  List<BrainVizEdge> _lastEdges = const [];
  Map<String, int> _lastIdToIndex = const {};
  ActivePulsePool? _lastPulsePool;

  double pulsePhase = 0.0;

  void _ensureNodeBuffers(int count) {
    if (count <= _nodeCapacity) return;
    _nodeCapacity = math.max(64, count);
    _screenX = Float32List(_nodeCapacity);
    _screenY = Float32List(_nodeCapacity);
    _screenZ = Float32List(_nodeCapacity);
    _screenScale = Float32List(_nodeCapacity);
    _nodeVisible = Uint8List(_nodeCapacity);
    _sortIndices = Int32List(_nodeCapacity);
  }

  void _updateViewProjectionMatrix(
    Size size,
    double yaw,
    double pitch,
    double zoom,
    Offset pan,
  ) {
    final centerX = size.width * 0.5 + pan.dx;
    final centerY = size.height * 0.5 + pan.dy;
    final baseRadius = math.min(size.width, size.height) * 0.34 * zoom;
    const fov = 3.2;

    _viewMatrix
      ..setIdentity()
      ..rotateX(pitch)
      ..rotateY(yaw);

    _projMatrix
      ..setIdentity()
      ..setEntry(3, 2, 1.0 / fov);

    _screenMatrix
      ..setIdentity()
      ..setEntry(0, 0, baseRadius)
      ..setEntry(1, 1, baseRadius)
      ..setEntry(0, 3, centerX)
      ..setEntry(1, 3, centerY);

    _vpMatrix
      ..setFrom(_screenMatrix)
      ..multiply(_projMatrix)
      ..multiply(_viewMatrix);
  }

  static double _distToSegment(Offset p, Offset a, Offset b) {
    final dx = b.dx - a.dx;
    final dy = b.dy - a.dy;
    final lenSq = dx * dx + dy * dy;
    if (lenSq <= 1e-6) return (p - a).distance;
    final t = (((p.dx - a.dx) * dx + (p.dy - a.dy) * dy) / lenSq).clamp(
      0.0,
      1.0,
    );
    final proj = Offset(a.dx + t * dx, a.dy + t * dy);
    return (p - proj).distance;
  }

  void _quicksortByDepth(int low, int high) {
    if (low >= high) return;
    final pivot = _screenZ[_sortIndices[(low + high) >> 1]];
    var i = low;
    var j = high;
    while (i <= j) {
      while (_screenZ[_sortIndices[i]] > pivot) {
        i++;
      }
      while (_screenZ[_sortIndices[j]] < pivot) {
        j--;
      }
      if (i <= j) {
        final tmp = _sortIndices[i];
        _sortIndices[i] = _sortIndices[j];
        _sortIndices[j] = tmp;
        i++;
        j--;
      }
    }
    if (low < j) _quicksortByDepth(low, j);
    if (i < high) _quicksortByDepth(i, high);
  }

  static Float32List _growFloat32(Float32List src, int newLen) {
    final dst = Float32List(newLen);
    dst.setRange(0, src.length, src);
    return dst;
  }

  static Int32List _growInt32(Int32List src, int newLen) {
    final dst = Int32List(newLen);
    dst.setRange(0, src.length, src);
    return dst;
  }
}
