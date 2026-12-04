import 'dart:math' as math;
import 'dart:typed_data';
import 'dart:ui' as ui;

import 'package:flutter/widgets.dart';

import '../theme/ui_tokens.dart';
import '../theme/ui_theme.dart';
import 'active_pulse_pool.dart';
import 'brain_viz_models.dart';
import 'brain_viz_theme.dart';

/// Result of hit-testing a pointer tap or hover in the 3D brain scene.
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

/// World-space GPU-batched 3D renderer for the Whole-Brain Observatory.
///
/// Updates camera orbit (`yaw`, `pitch`), pan, and zoom via a single homogeneous
/// `Matrix4` view-projection transform in `O(1)`. Never calls `canvas.saveLayer`,
/// never reparses SVGs, and never resets in-flight [ActivePulsePool] comets.
class WholeBrainPainter extends CustomPainter {
  WholeBrainPainter({
    required this.engine,
    required this.palette,
    required this.shaderMode,
    required this.nodes,
    required this.edges,
    required this.positions,
    required this.idToIndex,
    required this.pulsePool,
    required this.yaw,
    required this.pitch,
    required this.zoom,
    required this.pan,
    required this.compact,
    this.selectedElementId,
    this.hoveredElementId,
    this.highlightedTraceId,
    super.repaint,
  });

  final WholeBrainRenderEngine engine;
  final BrainVizPalette palette;
  final IcBrainShaderMode shaderMode;
  final List<BrainVizNode> nodes;
  final List<BrainVizEdge> edges;
  final Float32List positions;
  final Map<String, int> idToIndex;
  final ActivePulsePool pulsePool;
  final double yaw;
  final double pitch;
  final double zoom;
  final Offset pan;
  final bool compact;
  final String? selectedElementId;
  final String? hoveredElementId;
  final String? highlightedTraceId;

  @override
  void paint(Canvas canvas, Size size) {
    engine.paint(
      canvas: canvas,
      size: size,
      palette: palette,
      shaderMode: shaderMode,
      nodes: nodes,
      edges: edges,
      positions: positions,
      idToIndex: idToIndex,
      pulsePool: pulsePool,
      yaw: yaw,
      pitch: pitch,
      zoom: zoom,
      pan: pan,
      compact: compact,
      selectedElementId: selectedElementId,
      hoveredElementId: hoveredElementId,
      highlightedTraceId: highlightedTraceId,
    );
  }

  @override
  bool shouldRepaint(covariant WholeBrainPainter oldDelegate) =>
      oldDelegate.yaw != yaw ||
      oldDelegate.pitch != pitch ||
      oldDelegate.zoom != zoom ||
      oldDelegate.pan != pan ||
      oldDelegate.palette != palette ||
      oldDelegate.shaderMode != shaderMode ||
      oldDelegate.compact != compact ||
      oldDelegate.selectedElementId != selectedElementId ||
      oldDelegate.hoveredElementId != hoveredElementId ||
      oldDelegate.highlightedTraceId != highlightedTraceId ||
      !identical(oldDelegate.positions, positions) ||
      !identical(oldDelegate.nodes, nodes) ||
      !identical(oldDelegate.edges, edges);
}

/// Reusable preallocated GPU-batched render engine shared between
/// [WholeBrainPainter] and `WholeBrainRenderBox`.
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

  // Preallocated batched line buffers [x0, y0, x1, y1, ...].
  Float32List _dimEdgeLines = Float32List(1024 * 4);
  Float32List _activeEdgeLines = Float32List(1024 * 4);
  Float32List _highlightEdgeLines = Float32List(512 * 4);

  // Preallocated batched point buffers [x0, y0, ...].
  Float32List _dustPoints = Float32List(4096 * 2);
  Float32List _glowPoints = Float32List(4096 * 2);

  // Preallocated batched comet triangle ribbon buffers.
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

  // Hit-test cache of last painted pulse heads.
  final Float32List _hitPulseX = Float32List(ActivePulsePool.defaultCapacity);
  final Float32List _hitPulseY = Float32List(ActivePulsePool.defaultCapacity);
  final Int32List _hitPulseSlot = Int32List(ActivePulsePool.defaultCapacity);
  int _hitPulseCount = 0;

  // Reusable Paint instances (zero allocations per frame).
  final Paint _linePaint = Paint()
    ..style = PaintingStyle.stroke
    ..strokeCap = StrokeCap.round;
  final Paint _pointPaint = Paint()
    ..style = PaintingStyle.stroke
    ..strokeCap = StrokeCap.round;
  final Paint _fillPaint = Paint()..style = PaintingStyle.fill;
  final Paint _vertexPaint = Paint()..style = PaintingStyle.fill;
  final Paint _ringPaint = Paint()..style = PaintingStyle.stroke;

  // Label layout cache & screen-space collision boxes.
  final Map<String, TextPainter> _labelCache = {};
  final List<Rect> _occupiedLabelRects = [];

  List<BrainVizNode> _lastNodes = const [];
  List<BrainVizEdge> _lastEdges = const [];
  Map<String, int> _lastIdToIndex = const {};
  ActivePulsePool? _lastPulsePool;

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

  /// Updates the single `Matrix4` perspective view-projection matrix in `O(1)`.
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

    // View rotation: RotateX(pitch) * RotateY(yaw)
    _viewMatrix
      ..setIdentity()
      ..rotateX(pitch)
      ..rotateY(yaw);

    // Perspective homogeneous divisor: w = 1 + rz / fov
    _projMatrix
      ..setIdentity()
      ..setEntry(3, 2, 1.0 / fov);

    // Screen scale & viewport center placed in homogeneous translation column
    // so perspective divide keeps center fixed at (centerX, centerY).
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

  void paint({
    required Canvas canvas,
    required Size size,
    required BrainVizPalette palette,
    required IcBrainShaderMode shaderMode,
    required List<BrainVizNode> nodes,
    required List<BrainVizEdge> edges,
    required Float32List positions,
    required Map<String, int> idToIndex,
    required ActivePulsePool pulsePool,
    required double yaw,
    required double pitch,
    required double zoom,
    required Offset pan,
    required bool compact,
    String? selectedElementId,
    String? hoveredElementId,
    String? highlightedTraceId,
  }) {
    if (size.isEmpty) return;

    _lastNodes = nodes;
    _lastEdges = edges;
    _lastIdToIndex = idToIndex;
    _lastPulsePool = pulsePool;

    final lod = compact
        ? BrainSemanticZoomTier.meso
        : BrainSemanticZoomTier.fromZoom(zoom);

    _updateViewProjectionMatrix(size, yaw, pitch, zoom, pan);
    _paintAtmosphere(canvas, size, palette, shaderMode, yaw, pitch, zoom, pan);

    final n = nodes.length;
    if (n == 0 || positions.length < n * 3) return;
    _ensureNodeBuffers(n);

    // 1. Project all world coordinates through the single Matrix4 in one tight loop.
    final m = _vpMatrix.storage;
    final m0 = m[0], m4 = m[4], m8 = m[8], m12 = m[12];
    final m1 = m[1], m5 = m[5], m9 = m[9], m13 = m[13];
    final m2 = m[2], m6 = m[6], m10 = m[10], m14 = m[14];
    final m3 = m[3], m7 = m[7], m11 = m[11], m15 = m[15];

    var dustCount = 0;
    for (var i = 0; i < n; i++) {
      final pBase = i * 3;
      final wx = positions[pBase];
      final wy = positions[pBase + 1];
      final wz = positions[pBase + 2];

      final cx = m0 * wx + m4 * wy + m8 * wz + m12;
      final cy = m1 * wx + m5 * wy + m9 * wz + m13;
      final cz = m2 * wx + m6 * wy + m10 * wz + m14;
      final cw = m3 * wx + m7 * wy + m11 * wz + m15;

      if (cw <= 0.12) {
        _nodeVisible[i] = 0;
        _screenZ[i] = 999.0;
        continue;
      }

      final invW = 1.0 / cw;
      final sx = cx * invW;
      final sy = cy * invW;
      final sz = cz * invW;
      _screenX[i] = sx;
      _screenY[i] = sy;
      _screenZ[i] = sz;
      _screenScale[i] = invW;

      final tier = nodes[i].tier;
      final visible = switch (lod) {
        BrainSemanticZoomTier.macro => tier == 0,
        BrainSemanticZoomTier.meso => tier <= 1,
        BrainSemanticZoomTier.micro => true,
      };
      _nodeVisible[i] = visible ? 1 : 0;

      // In Macro zoom, draw Tier 1 nodes as subtle cortical dust via drawRawPoints.
      if (lod == BrainSemanticZoomTier.macro && tier == 1) {
        if ((dustCount + 1) * 2 > _dustPoints.length) {
          _dustPoints = _growFloat32(_dustPoints, _dustPoints.length * 2);
        }
        _dustPoints[dustCount * 2] = sx;
        _dustPoints[dustCount * 2 + 1] = sy;
        dustCount++;
      }
    }

    if (dustCount > 0) {
      _pointPaint
        ..color = palette.colors.textMuted.withValues(alpha: 0.28)
        ..strokeWidth = 2.2;
      canvas.drawRawPoints(
        ui.PointMode.points,
        Float32List.sublistView(_dustPoints, 0, dustCount * 2),
        _pointPaint,
      );
    }

    // Collect node IDs participating in the active causal trace if one is selected.
    final traceNodeIds = <String>{};
    if (highlightedTraceId != null && highlightedTraceId.isNotEmpty) {
      for (var i = 0; i < pulsePool.capacity; i++) {
        if (pulsePool.activeFlags[i] == 0) continue;
        if (pulsePool.traceIds[i] == highlightedTraceId) {
          final fi = pulsePool.fromIndices[i];
          final ti = pulsePool.toIndices[i];
          if (fi >= 0 && fi < n) traceNodeIds.add(nodes[fi].id);
          if (ti >= 0 && ti < n) traceNodeIds.add(nodes[ti].id);
        }
      }
    }

    // 2. GPU-batched edges via Canvas.drawRawPoints(PointMode.lines, ...).
    _paintEdgesBatched(
      canvas: canvas,
      palette: palette,
      nodes: nodes,
      edges: edges,
      idToIndex: idToIndex,
      lod: lod,
      selectedElementId: selectedElementId,
      hoveredElementId: hoveredElementId,
      traceNodeIds: traceNodeIds,
    );

    // 3. GPU-batched active 3D Bezier comet tails + heads from ActivePulsePool.
    _paintPulsesBatched(
      canvas: canvas,
      palette: palette,
      nodes: nodes,
      idToIndex: idToIndex,
      positions: positions,
      n: n,
      lod: lod,
      pulsePool: pulsePool,
      highlightedTraceId: highlightedTraceId,
    );

    // 4. Sort visible nodes back-to-front and render them.
    var visCount = 0;
    for (var i = 0; i < n; i++) {
      if (_nodeVisible[i] == 1) {
        _sortIndices[visCount++] = i;
      }
    }
    if (visCount > 1) {
      _quicksortByDepth(0, visCount - 1);
    }

    // Batch ambient glow halos for visible non-lobe nodes in one drawRawPoints pass.
    var glowCount = 0;
    for (var k = 0; k < visCount; k++) {
      final idx = _sortIndices[k];
      final node = nodes[idx];
      if (node.tier == 0) continue;
      if ((glowCount + 1) * 2 > _glowPoints.length) {
        _glowPoints = _growFloat32(_glowPoints, _glowPoints.length * 2);
      }
      _glowPoints[glowCount * 2] = _screenX[idx];
      _glowPoints[glowCount * 2 + 1] = _screenY[idx];
      glowCount++;
    }
    if (glowCount > 0 && lod != BrainSemanticZoomTier.macro) {
      _pointPaint
        ..color = palette.colors.accent.withValues(alpha: 0.14)
        ..strokeWidth =
            (lod == BrainSemanticZoomTier.micro ? 14.0 : 10.0) *
            zoom.clamp(0.8, 1.8);
      canvas.drawRawPoints(
        ui.PointMode.points,
        Float32List.sublistView(_glowPoints, 0, glowCount * 2),
        _pointPaint,
      );
    }

    _occupiedLabelRects.clear();
    var drawnLabels = 0;
    final hasTraceFilter =
        highlightedTraceId != null && highlightedTraceId.isNotEmpty;

    for (var k = 0; k < visCount; k++) {
      final idx = _sortIndices[k];
      final node = nodes[idx];
      final sx = _screenX[idx];
      final sy = _screenY[idx];
      final depth = _screenZ[idx];
      final scale = _screenScale[idx];

      final isSelected = node.id == selectedElementId;
      final isHovered = node.id == hoveredElementId;
      final inTrace = traceNodeIds.contains(node.id);
      final dim = hasTraceFilter && !inTrace && !isSelected && !isHovered;

      final depthAlpha =
          (1.0 - depth * 0.22).clamp(0.32, 1.0) * (dim ? 0.35 : 1.0);
      final baseRadius = switch (node.tier) {
        0 => (compact ? 13.0 : 18.0) * scale,
        1 => (compact ? 7.5 : 9.5) * scale,
        _ => (compact ? 4.5 : 6.0) * scale,
      };
      final toneColor = palette.colorForNode(node);

      _paintNodePrimitive(
        canvas: canvas,
        palette: palette,
        shaderMode: shaderMode,
        center: Offset(sx, sy),
        radius: baseRadius,
        depthAlpha: depthAlpha,
        toneColor: toneColor,
        tier: node.tier,
        isSelected: isSelected,
        isHovered: isHovered || inTrace,
      );

      final shouldLabel =
          !compact &&
          drawnLabels < _maxLabelsPerFrame &&
          (isSelected ||
              isHovered ||
              inTrace ||
              node.tier == 0 ||
              (lod == BrainSemanticZoomTier.meso &&
                  node.tier == 1 &&
                  scale > 0.78) ||
              (lod == BrainSemanticZoomTier.micro && scale > 0.72));

      if (shouldLabel && node.label.isNotEmpty) {
        final labelDrawn = _paintNodeLabel(
          canvas: canvas,
          palette: palette,
          center: Offset(sx, sy + baseRadius + 11.0 * scale.clamp(0.8, 1.2)),
          text: node.label,
          depthAlpha: depthAlpha,
          accentColor: isSelected || inTrace ? toneColor : null,
          emphasized: node.tier == 0 || isSelected || isHovered,
        );
        if (labelDrawn) drawnLabels++;
      }
    }
  }

  void _paintAtmosphere(
    Canvas canvas,
    Size size,
    BrainVizPalette palette,
    IcBrainShaderMode shaderMode,
    double yaw,
    double pitch,
    double zoom,
    Offset pan,
  ) {
    final c = palette.colors;
    final center = Offset(
      size.width * 0.5 + pan.dx,
      size.height * 0.5 + pan.dy,
    );
    final radius =
        math.min(size.width, size.height) * 0.36 * zoom.clamp(0.5, 2.2);

    _fillPaint.shader = ui.Gradient.radial(
      center,
      radius * 1.65,
      [
        c.accent.withValues(alpha: c.isDark ? 0.14 : 0.08),
        c.ambientGlow.withValues(alpha: c.isDark ? 0.05 : 0.025),
        c.surfacePage.withValues(alpha: 0.0),
      ],
      const [0.0, 0.55, 1.0],
    );
    canvas.drawCircle(center, radius * 1.65, _fillPaint);
    _fillPaint.shader = null;

    _ringPaint.strokeWidth = 1.0;
    switch (shaderMode) {
      case IcBrainShaderMode.architecturalBlueprint:
        _ringPaint.color = c.borderHairline.withValues(alpha: 0.35);
        const step = 42.0;
        for (var x = center.dx % step; x < size.width; x += step) {
          canvas.drawLine(Offset(x, 0), Offset(x, size.height), _ringPaint);
        }
        for (var y = center.dy % step; y < size.height; y += step) {
          canvas.drawLine(Offset(0, y), Offset(size.width, y), _ringPaint);
        }
        _ringPaint.color = c.borderStrong.withValues(alpha: 0.25);
        for (final s in [0.58, 0.96, 1.32]) {
          canvas.drawCircle(center, radius * s, _ringPaint);
        }
      case IcBrainShaderMode.wireframeHud:
        _ringPaint.color = c.accent.withValues(alpha: 0.22);
        for (final s in [0.55, 0.94, 1.28]) {
          canvas.drawCircle(center, radius * s, _ringPaint);
        }
        _ringPaint.color = c.accent.withValues(alpha: 0.12);
        for (var i = 0; i < 8; i++) {
          final a = i * math.pi / 4 + yaw * 0.25;
          final dir = Offset(math.cos(a), math.sin(a));
          canvas.drawLine(
            center + dir * (radius * 0.35),
            center + dir * (radius * 1.28),
            _ringPaint,
          );
        }
      case IcBrainShaderMode.starMapConstellation:
        _ringPaint.color = c.borderHairline.withValues(alpha: 0.35);
        for (final s in [0.62, 1.0, 1.38]) {
          canvas.drawOval(
            Rect.fromCenter(
              center: center,
              width: radius * 2.3 * s,
              height: radius * 0.85 * s,
            ),
            _ringPaint,
          );
        }
      case IcBrainShaderMode.volumetricGlass:
        _ringPaint.color = c.borderHairline.withValues(
          alpha: c.isDark ? 0.30 : 0.42,
        );
        final tilt = 0.65 + pitch.abs().clamp(0.0, 1.0) * 0.35;
        for (final s in [0.58, 0.98, 1.34]) {
          canvas.drawOval(
            Rect.fromCenter(
              center: center,
              width: radius * 2.2 * s,
              height: radius * 0.78 * s * tilt,
            ),
            _ringPaint,
          );
        }
    }
  }

  void _paintEdgesBatched({
    required Canvas canvas,
    required BrainVizPalette palette,
    required List<BrainVizNode> nodes,
    required List<BrainVizEdge> edges,
    required Map<String, int> idToIndex,
    required BrainSemanticZoomTier lod,
    required String? selectedElementId,
    required String? hoveredElementId,
    required Set<String> traceNodeIds,
  }) {
    var dimCount = 0;
    var activeCount = 0;
    var hlCount = 0;

    for (var i = 0; i < edges.length; i++) {
      final e = edges[i];
      var fi = idToIndex[e.fromId];
      var ti = idToIndex[e.toId];
      if (fi == null || ti == null) continue;
      if (_nodeVisible[fi] == 0 || _nodeVisible[ti] == 0) {
        if (lod != BrainSemanticZoomTier.macro || e.tier > 1) continue;
        // Bundle cross-lobe edges up to their owning Tier 0 Lobes in Macro zoom.
        if (_nodeVisible[fi] == 0) {
          fi = idToIndex[nodes[fi].lobeId];
        }
        if (_nodeVisible[ti] == 0) {
          ti = idToIndex[nodes[ti].lobeId];
        }
        if (fi == null || ti == null || fi == ti) continue;
        if (_nodeVisible[fi] == 0 || _nodeVisible[ti] == 0) continue;
      }

      final x0 = _screenX[fi];
      final y0 = _screenY[fi];
      final x1 = _screenX[ti];
      final y1 = _screenY[ti];

      final isHighlighted =
          e.id == selectedElementId ||
          e.id == hoveredElementId ||
          e.fromId == selectedElementId ||
          e.toId == selectedElementId ||
          e.fromId == hoveredElementId ||
          e.toId == hoveredElementId ||
          (traceNodeIds.contains(e.fromId) && traceNodeIds.contains(e.toId));

      if (isHighlighted) {
        if ((hlCount + 1) * 4 > _highlightEdgeLines.length) {
          _highlightEdgeLines = _growFloat32(
            _highlightEdgeLines,
            _highlightEdgeLines.length * 2,
          );
        }
        final b = hlCount * 4;
        _highlightEdgeLines[b] = x0;
        _highlightEdgeLines[b + 1] = y0;
        _highlightEdgeLines[b + 2] = x1;
        _highlightEdgeLines[b + 3] = y1;
        hlCount++;
      } else if (e.active) {
        if ((activeCount + 1) * 4 > _activeEdgeLines.length) {
          _activeEdgeLines = _growFloat32(
            _activeEdgeLines,
            _activeEdgeLines.length * 2,
          );
        }
        final b = activeCount * 4;
        _activeEdgeLines[b] = x0;
        _activeEdgeLines[b + 1] = y0;
        _activeEdgeLines[b + 2] = x1;
        _activeEdgeLines[b + 3] = y1;
        activeCount++;
      } else {
        if ((dimCount + 1) * 4 > _dimEdgeLines.length) {
          _dimEdgeLines = _growFloat32(_dimEdgeLines, _dimEdgeLines.length * 2);
        }
        final b = dimCount * 4;
        _dimEdgeLines[b] = x0;
        _dimEdgeLines[b + 1] = y0;
        _dimEdgeLines[b + 2] = x1;
        _dimEdgeLines[b + 3] = y1;
        dimCount++;
      }
    }

    if (dimCount > 0) {
      _linePaint
        ..color = traceNodeIds.isNotEmpty
            ? palette.edgeDimmed
            : palette.edgeWire
        ..strokeWidth = 1.0;
      canvas.drawRawPoints(
        ui.PointMode.lines,
        Float32List.sublistView(_dimEdgeLines, 0, dimCount * 4),
        _linePaint,
      );
    }

    if (activeCount > 0) {
      _linePaint
        ..color = palette.colors.accent.withValues(alpha: 0.42)
        ..strokeWidth = 1.4;
      canvas.drawRawPoints(
        ui.PointMode.lines,
        Float32List.sublistView(_activeEdgeLines, 0, activeCount * 4),
        _linePaint,
      );
    }

    if (hlCount > 0) {
      _linePaint
        ..color = palette.colors.accent.withValues(alpha: 0.85)
        ..strokeWidth = 2.2;
      canvas.drawRawPoints(
        ui.PointMode.lines,
        Float32List.sublistView(_highlightEdgeLines, 0, hlCount * 4),
        _linePaint,
      );
    }

    // In Meso/Micro zoom, draw edge alias labels for highlighted or selected edges.
    if (lod != BrainSemanticZoomTier.macro && hlCount > 0) {
      var edgeLabels = 0;
      for (var i = 0; i < edges.length && edgeLabels < 10; i++) {
        final e = edges[i];
        if (e.signalAlias.isEmpty) continue;
        final isRel =
            e.id == selectedElementId ||
            e.id == hoveredElementId ||
            e.fromId == selectedElementId ||
            e.toId == selectedElementId;
        if (!isRel) continue;
        final fi = idToIndex[e.fromId];
        final ti = idToIndex[e.toId];
        if (fi == null || ti == null) continue;
        if (_nodeVisible[fi] == 0 || _nodeVisible[ti] == 0) continue;
        final mid = Offset(
          (_screenX[fi] + _screenX[ti]) * 0.5,
          (_screenY[fi] + _screenY[ti]) * 0.5,
        );
        if (_paintNodeLabel(
          canvas: canvas,
          palette: palette,
          center: mid,
          text: e.signalAlias,
          depthAlpha: 0.9,
          accentColor: palette.colorForEdgeKind(e.kind),
          emphasized: false,
        )) {
          edgeLabels++;
        }
      }
    }
  }

  void _paintPulsesBatched({
    required Canvas canvas,
    required BrainVizPalette palette,
    required List<BrainVizNode> nodes,
    required Map<String, int> idToIndex,
    required Float32List positions,
    required int n,
    required BrainSemanticZoomTier lod,
    required ActivePulsePool pulsePool,
    required String? highlightedTraceId,
  }) {
    _pulseHeadCounts.fillRange(0, _pulseHeadCounts.length, 0);
    _hitPulseCount = 0;

    final m = _vpMatrix.storage;
    final m0 = m[0], m4 = m[4], m8 = m[8], m12 = m[12];
    final m1 = m[1], m5 = m[5], m9 = m[9], m13 = m[13];
    final m3 = m[3], m7 = m[7], m11 = m[11], m15 = m[15];

    var triVertCount = 0;
    final hasTraceFilter =
        highlightedTraceId != null && highlightedTraceId.isNotEmpty;

    for (var i = 0; i < pulsePool.capacity; i++) {
      if (pulsePool.activeFlags[i] == 0) continue;
      var fi = pulsePool.fromIndices[i];
      var ti = pulsePool.toIndices[i];
      if (fi < 0 || fi >= n || ti < 0 || ti >= n) continue;

      if (lod == BrainSemanticZoomTier.macro) {
        if (_nodeVisible[fi] == 0) {
          fi = idToIndex[nodes[fi].lobeId] ?? fi;
        }
        if (_nodeVisible[ti] == 0) {
          ti = idToIndex[nodes[ti].lobeId] ?? ti;
        }
        if (fi == ti) continue;
      }

      final fBase = fi * 3;
      final tBase = ti * 3;
      final x0 = positions[fBase];
      final y0 = positions[fBase + 1];
      final z0 = positions[fBase + 2];
      final x2 = positions[tBase];
      final y2 = positions[tBase + 1];
      final z2 = positions[tBase + 2];

      // 3D Quadratic Bezier control point arching outward from cortical origin.
      final mx = (x0 + x2) * 0.5;
      final my = (y0 + y2) * 0.5;
      final mz = (z0 + z2) * 0.5;
      final dx = x2 - x0;
      final dy = y2 - y0;
      final dz = z2 - z0;
      final chord = math.sqrt(dx * dx + dy * dy + dz * dz + 1e-6);
      final arch = math.min(0.45, chord * 0.34);
      final mLen = math.sqrt(mx * mx + my * my + mz * mz + 1e-6);
      final x1 = mx + (mx / mLen) * arch;
      final y1 = my + (my / mLen) * arch + arch * 0.28;
      final z1 = mz + (mz / mLen) * arch;

      final tHead = pulsePool.progressValues[i].clamp(0.0, 1.0);
      final tTail = math.max(0.0, tHead - 0.32);

      final kindIdx = pulsePool.kindIndices[i].clamp(
        0,
        BrainActivityKind.values.length - 1,
      );
      final isErr = pulsePool.isErrorFlags[i] != 0;
      final kind = BrainActivityKind.values[kindIdx];
      final color = palette.colorForActivity(kind, isError: isErr);
      final inTrace =
          !hasTraceFilter || pulsePool.traceIds[i] == highlightedTraceId;
      final baseAlpha = inTrace ? 0.95 : 0.22;

      var prevSx = 0.0;
      var prevSy = 0.0;
      var prevNx = 0.0;
      var prevNy = 0.0;
      var prevValid = false;
      var headSx = 0.0;
      var headSy = 0.0;
      var headValid = false;

      for (var s = 0; s <= _cometSegments; s++) {
        final u = s / _cometSegments;
        final t = tTail + (tHead - tTail) * u;
        final invT = 1.0 - t;
        final w0 = invT * invT;
        final w1 = 2.0 * invT * t;
        final w2 = t * t;

        final wx = w0 * x0 + w1 * x1 + w2 * x2;
        final wy = w0 * y0 + w1 * y1 + w2 * y2;
        final wz = w0 * z0 + w1 * z1 + w2 * z2;

        final cw = m3 * wx + m7 * wy + m11 * wz + m15;
        if (cw <= 0.12) {
          prevValid = false;
          continue;
        }
        final invW = 1.0 / cw;
        final sx = (m0 * wx + m4 * wy + m8 * wz + m12) * invW;
        final sy = (m1 * wx + m5 * wy + m9 * wz + m13) * invW;

        if (s == _cometSegments) {
          headSx = sx;
          headSy = sy;
          headValid = true;
        }

        if (prevValid) {
          final segDx = sx - prevSx;
          final segDy = sy - prevSy;
          final segLen = math.sqrt(segDx * segDx + segDy * segDy + 1e-6);
          final nx = -segDy / segLen;
          final ny = segDx / segLen;

          final halfW0 = (0.8 + (s - 1) / _cometSegments * 2.8) * invW;
          final halfW1 = (0.8 + u * 2.8) * invW;
          final a0 = (((s - 1) / _cometSegments) * baseAlpha).clamp(0.0, 1.0);
          final a1 = (u * baseAlpha).clamp(0.0, 1.0);
          final c0 = color.withValues(alpha: a0).toARGB32();
          final c1 = color.withValues(alpha: a1).toARGB32();

          if (triVertCount + 6 > _cometTriColors.length) {
            final nextVerts = _cometTriColors.length * 2;
            _cometTriVerts = _growFloat32(_cometTriVerts, nextVerts * 2);
            _cometTriColors = _growInt32(_cometTriColors, nextVerts);
          }

          final vOff = triVertCount * 2;
          // Triangle 1: prevA, prevB, currA
          _cometTriVerts[vOff] = prevSx + prevNx * halfW0;
          _cometTriVerts[vOff + 1] = prevSy + prevNy * halfW0;
          _cometTriColors[triVertCount] = c0;

          _cometTriVerts[vOff + 2] = prevSx - prevNx * halfW0;
          _cometTriVerts[vOff + 3] = prevSy - prevNy * halfW0;
          _cometTriColors[triVertCount + 1] = c0;

          _cometTriVerts[vOff + 4] = sx + nx * halfW1;
          _cometTriVerts[vOff + 5] = sy + ny * halfW1;
          _cometTriColors[triVertCount + 2] = c1;

          // Triangle 2: prevB, currB, currA
          _cometTriVerts[vOff + 6] = prevSx - prevNx * halfW0;
          _cometTriVerts[vOff + 7] = prevSy - prevNy * halfW0;
          _cometTriColors[triVertCount + 3] = c0;

          _cometTriVerts[vOff + 8] = sx - nx * halfW1;
          _cometTriVerts[vOff + 9] = sy - ny * halfW1;
          _cometTriColors[triVertCount + 4] = c1;

          _cometTriVerts[vOff + 10] = sx + nx * halfW1;
          _cometTriVerts[vOff + 11] = sy + ny * halfW1;
          _cometTriColors[triVertCount + 5] = c1;

          triVertCount += 6;
          prevNx = nx;
          prevNy = ny;
        } else {
          prevNx = 0.0;
          prevNy = 1.0;
        }
        prevSx = sx;
        prevSy = sy;
        prevValid = true;
      }

      if (headValid) {
        final bucket = isErr ? BrainActivityKind.fault.index : kindIdx;
        final count = _pulseHeadCounts[bucket];
        var arr = _pulseHeadByKind[bucket];
        if ((count + 1) * 2 > arr.length) {
          arr = _growFloat32(arr, arr.length * 2);
          _pulseHeadByKind[bucket] = arr;
        }
        arr[count * 2] = headSx;
        arr[count * 2 + 1] = headSy;
        _pulseHeadCounts[bucket] = count + 1;

        if (_hitPulseCount < _hitPulseX.length) {
          _hitPulseX[_hitPulseCount] = headSx;
          _hitPulseY[_hitPulseCount] = headSy;
          _hitPulseSlot[_hitPulseCount] = i;
          _hitPulseCount++;
        }
      }
    }

    if (triVertCount >= 3) {
      final vertices = ui.Vertices.raw(
        ui.VertexMode.triangles,
        Float32List.sublistView(_cometTriVerts, 0, triVertCount * 2),
        colors: Int32List.sublistView(_cometTriColors, 0, triVertCount),
      );
      canvas.drawVertices(vertices, ui.BlendMode.srcOver, _vertexPaint);
    }

    for (var k = 0; k < BrainActivityKind.values.length; k++) {
      final count = _pulseHeadCounts[k];
      if (count == 0) continue;
      final kind = BrainActivityKind.values[k];
      final color = palette.colorForActivity(kind);
      final pts = Float32List.sublistView(_pulseHeadByKind[k], 0, count * 2);

      // Soft outer halo + crisp bright comet head via batched drawRawPoints.
      _pointPaint
        ..color = color.withValues(alpha: 0.34)
        ..strokeWidth = 11.0;
      canvas.drawRawPoints(ui.PointMode.points, pts, _pointPaint);

      _pointPaint
        ..color = color
        ..strokeWidth = 4.6;
      canvas.drawRawPoints(ui.PointMode.points, pts, _pointPaint);

      _pointPaint
        ..color = palette.haloHighlight.withValues(alpha: 0.92)
        ..strokeWidth = 2.0;
      canvas.drawRawPoints(ui.PointMode.points, pts, _pointPaint);
    }
  }

  void _paintNodePrimitive({
    required Canvas canvas,
    required BrainVizPalette palette,
    required IcBrainShaderMode shaderMode,
    required Offset center,
    required double radius,
    required double depthAlpha,
    required Color toneColor,
    required int tier,
    required bool isSelected,
    required bool isHovered,
  }) {
    if (isSelected || isHovered || tier == 0) {
      _fillPaint.color = toneColor.withValues(
        alpha: (isSelected ? 0.28 : 0.14) * depthAlpha,
      );
      canvas.drawCircle(
        center,
        radius * (isSelected ? 1.85 : 1.45),
        _fillPaint,
      );
    }

    if (tier == 0 && shaderMode == IcBrainShaderMode.volumetricGlass) {
      final rect = Rect.fromCircle(center: center, radius: radius);
      _fillPaint.shader = ui.Gradient.radial(
        center - Offset(radius * 0.35, radius * 0.35),
        radius * 1.15,
        [
          Color.lerp(
            toneColor,
            palette.haloHighlight,
            0.55,
          )!.withValues(alpha: depthAlpha),
          toneColor.withValues(alpha: 0.92 * depthAlpha),
          Color.lerp(
            toneColor,
            palette.colors.surfaceInk,
            0.48,
          )!.withValues(alpha: depthAlpha),
        ],
        const [0.0, 0.55, 1.0],
      );
      canvas.drawOval(rect, _fillPaint);
      _fillPaint.shader = null;
    } else {
      _fillPaint.color = toneColor.withValues(alpha: 0.92 * depthAlpha);
      canvas.drawCircle(center, radius, _fillPaint);
    }

    if (tier == 0 || isSelected || isHovered) {
      _ringPaint
        ..color = (isSelected ? palette.colors.textStrong : toneColor)
            .withValues(alpha: (isSelected ? 0.95 : 0.58) * depthAlpha)
        ..strokeWidth = isSelected ? 2.2 : 1.2;
      canvas.drawCircle(center, radius + (isSelected ? 2.5 : 0.5), _ringPaint);
    }
  }

  bool _paintNodeLabel({
    required Canvas canvas,
    required BrainVizPalette palette,
    required Offset center,
    required String text,
    required double depthAlpha,
    Color? accentColor,
    required bool emphasized,
  }) {
    final textColor = palette.labelText.withValues(alpha: depthAlpha);
    final key = '$text|${textColor.toARGB32()}|$emphasized';
    var tp = _labelCache[key];
    if (tp == null) {
      if (_labelCache.length >= _maxLabelCacheEntries) {
        _labelCache.clear();
      }
      tp = TextPainter(
        text: TextSpan(
          text: text,
          style: UiType.textStyle(
            emphasized ? 12 : 11.5,
            weight: emphasized ? FontWeight.w600 : FontWeight.w500,
            color: textColor,
          ),
        ),
        textDirection: TextDirection.ltr,
        maxLines: 1,
        ellipsis: '…',
      )..layout(maxWidth: 168);
      _labelCache[key] = tp;
    }

    final pillRect = Rect.fromCenter(
      center: center,
      width: tp.width + 12,
      height: tp.height + 5,
    );

    for (final r in _occupiedLabelRects) {
      if (r.overlaps(pillRect)) return false;
    }
    _occupiedLabelRects.add(pillRect);

    final rrect = RRect.fromRectAndRadius(pillRect, const Radius.circular(999));
    _fillPaint.color = palette.labelFill.withValues(alpha: depthAlpha * 0.9);
    canvas.drawRRect(rrect, _fillPaint);

    _ringPaint
      ..color = (accentColor ?? palette.labelBorder).withValues(
        alpha: 0.72 * depthAlpha,
      )
      ..strokeWidth = 1.0;
    canvas.drawRRect(rrect, _ringPaint);

    tp.paint(
      canvas,
      Offset(
        pillRect.center.dx - tp.width * 0.5,
        pillRect.center.dy - tp.height * 0.5,
      ),
    );
    return true;
  }

  /// Frontmost hit-testing against projected pulses, nodes, and edges.
  BrainHitResult? hitTest(Offset localPos, {double zoom = 1.0}) {
    // 1. Active comet heads (highest priority so clicking a flight inspects its trace).
    final pool = _lastPulsePool;
    if (pool != null) {
      var bestPulseDist = 16.0;
      var bestSlot = -1;
      for (var i = 0; i < _hitPulseCount; i++) {
        final dx = _hitPulseX[i] - localPos.dx;
        final dy = _hitPulseY[i] - localPos.dy;
        final d = math.sqrt(dx * dx + dy * dy);
        if (d < bestPulseDist) {
          bestPulseDist = d;
          bestSlot = _hitPulseSlot[i];
        }
      }
      if (bestSlot >= 0) {
        return BrainHitResult(
          elementId:
              pool.flightIds[bestSlot] ??
              pool.traceIds[bestSlot] ??
              'pulse:$bestSlot',
          elementKind: 'pulse',
          traceId: pool.traceIds[bestSlot] ?? '',
        );
      }
    }

    // 2. Visible nodes sorted front-to-back (smallest Z first).
    final n = _lastNodes.length;
    var bestNodeIdx = -1;
    var bestDepth = double.infinity;
    for (var i = 0; i < n; i++) {
      if (_nodeVisible[i] == 0) continue;
      final r = (_lastNodes[i].tier == 0 ? 22.0 : 14.0) * _screenScale[i] + 6.0;
      final dx = _screenX[i] - localPos.dx;
      final dy = _screenY[i] - localPos.dy;
      if (dx * dx + dy * dy <= r * r && _screenZ[i] < bestDepth) {
        bestDepth = _screenZ[i];
        bestNodeIdx = i;
      }
    }
    if (bestNodeIdx >= 0) {
      final node = _lastNodes[bestNodeIdx];
      return BrainHitResult(
        elementId: node.id,
        elementKind: node.kind.name,
        node: node,
      );
    }

    // 3. Visible edges (only in Meso/Micro or when close to a wire).
    var bestEdgeDist = 9.0;
    BrainVizEdge? bestEdge;
    for (final e in _lastEdges) {
      final fi = _lastIdToIndex[e.fromId];
      final ti = _lastIdToIndex[e.toId];
      if (fi == null || ti == null) continue;
      if (_nodeVisible[fi] == 0 || _nodeVisible[ti] == 0) continue;
      final d = _distToSegment(
        localPos,
        Offset(_screenX[fi], _screenY[fi]),
        Offset(_screenX[ti], _screenY[ti]),
      );
      if (d < bestEdgeDist) {
        bestEdgeDist = d;
        bestEdge = e;
      }
    }
    if (bestEdge != null) {
      return BrainHitResult(
        elementId: bestEdge.id,
        elementKind: 'edge',
        edge: bestEdge,
      );
    }
    return null;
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
