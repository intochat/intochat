part of 'whole_brain_painter.dart';

extension WholeBrainRenderEnginePaint on WholeBrainRenderEngine {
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

      if (lod == BrainSemanticZoomTier.macro && tier == 1) {
        if ((dustCount + 1) * 2 > _dustPoints.length) {
          _dustPoints = WholeBrainRenderEngine._growFloat32(
            _dustPoints,
            _dustPoints.length * 2,
          );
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

    var visCount = 0;
    for (var i = 0; i < n; i++) {
      if (_nodeVisible[i] == 1) {
        _sortIndices[visCount++] = i;
      }
    }
    if (visCount > 1) {
      _quicksortByDepth(0, visCount - 1);
    }

    var glowCount = 0;
    for (var k = 0; k < visCount; k++) {
      final idx = _sortIndices[k];
      final node = nodes[idx];
      if (node.tier == 0) continue;
      if ((glowCount + 1) * 2 > _glowPoints.length) {
        _glowPoints = WholeBrainRenderEngine._growFloat32(
          _glowPoints,
          _glowPoints.length * 2,
        );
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
        isStablePattern: node.isStablePattern,
      );

      final shouldLabel =
          !compact &&
          drawnLabels < WholeBrainRenderEngine._maxLabelsPerFrame &&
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
}
