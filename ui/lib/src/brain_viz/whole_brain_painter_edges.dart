part of 'whole_brain_painter.dart';

extension _WholeBrainRenderEngineEdges on WholeBrainRenderEngine {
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
    var inhibitCount = 0;

    for (var i = 0; i < edges.length; i++) {
      final e = edges[i];
      var fi = idToIndex[e.fromId];
      var ti = idToIndex[e.toId];
      if (fi == null || ti == null) continue;
      if (_nodeVisible[fi] == 0 || _nodeVisible[ti] == 0) {
        if (lod != BrainSemanticZoomTier.macro || e.tier > 1) continue;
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

      if (e.kind == BrainVizEdgeKind.inhibits) {
        if ((inhibitCount + 1) * 4 > _inhibitEdgeLines.length) {
          _inhibitEdgeLines = WholeBrainRenderEngine._growFloat32(
            _inhibitEdgeLines,
            _inhibitEdgeLines.length * 2,
          );
        }
        final b = inhibitCount * 4;
        _inhibitEdgeLines[b] = x0;
        _inhibitEdgeLines[b + 1] = y0;
        _inhibitEdgeLines[b + 2] = x1;
        _inhibitEdgeLines[b + 3] = y1;
        inhibitCount++;
      } else if (isHighlighted) {
        if ((hlCount + 1) * 4 > _highlightEdgeLines.length) {
          _highlightEdgeLines = WholeBrainRenderEngine._growFloat32(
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
      } else if ((e.weight - 1.0).abs() > 0.05) {
        final weightedColor = e.active
            ? palette.colors.accent.withValues(alpha: 0.56)
            : (traceNodeIds.isNotEmpty ? palette.edgeDimmed : palette.edgeWire);
        _linePaint
          ..color = weightedColor
          ..strokeWidth = (0.9 + e.weight.clamp(0.05, 4.0) * 0.85);
        canvas.drawLine(Offset(x0, y0), Offset(x1, y1), _linePaint);
      } else if (e.active) {
        if ((activeCount + 1) * 4 > _activeEdgeLines.length) {
          _activeEdgeLines = WholeBrainRenderEngine._growFloat32(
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
          _dimEdgeLines = WholeBrainRenderEngine._growFloat32(
            _dimEdgeLines,
            _dimEdgeLines.length * 2,
          );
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

    if (inhibitCount > 0) {
      _linePaint
        ..color = palette.faultCrimson.withValues(alpha: 0.82)
        ..strokeWidth = 1.9;
      canvas.drawRawPoints(
        ui.PointMode.lines,
        Float32List.sublistView(_inhibitEdgeLines, 0, inhibitCount * 4),
        _linePaint,
      );
    }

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
}
