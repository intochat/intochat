part of 'whole_brain_painter.dart';

extension _WholeBrainRenderEngineNodes on WholeBrainRenderEngine {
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
    required bool isStablePattern,
  }) {
    final stableFlash = isStablePattern
        ? 0.5 + 0.5 * math.sin(pulsePhase * math.pi * 2.0)
        : 0.0;
    final effectiveRadius = isStablePattern
        ? radius * (1.0 + 0.14 * stableFlash)
        : radius;

    if (isStablePattern) {
      final flashColor = Color.lerp(
        toneColor,
        palette.haloHighlight,
        0.45 * stableFlash,
      )!;
      _ringPaint
        ..color = flashColor.withValues(
          alpha: (0.34 + 0.56 * stableFlash) * depthAlpha,
        )
        ..strokeWidth = 1.4 + stableFlash * 1.4;
      canvas.drawCircle(
        center,
        effectiveRadius + 3.0 + stableFlash * 4.5,
        _ringPaint,
      );
    }

    if (isSelected || isHovered || tier == 0) {
      _fillPaint.color = toneColor.withValues(
        alpha: (isSelected ? 0.28 : 0.14) * depthAlpha,
      );
      canvas.drawCircle(
        center,
        effectiveRadius * (isSelected ? 1.85 : 1.45),
        _fillPaint,
      );
    }

    if (tier == 0 && shaderMode == IcBrainShaderMode.volumetricGlass) {
      final rect = Rect.fromCircle(center: center, radius: effectiveRadius);
      _fillPaint.shader = ui.Gradient.radial(
        center - Offset(effectiveRadius * 0.35, effectiveRadius * 0.35),
        effectiveRadius * 1.15,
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
      canvas.drawCircle(center, effectiveRadius, _fillPaint);
    }

    if (tier == 0 || isSelected || isHovered) {
      _ringPaint
        ..color = (isSelected ? palette.colors.textStrong : toneColor)
            .withValues(alpha: (isSelected ? 0.95 : 0.58) * depthAlpha)
        ..strokeWidth = isSelected ? 2.2 : 1.2;
      canvas.drawCircle(
        center,
        effectiveRadius + (isSelected ? 2.5 : 0.5),
        _ringPaint,
      );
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
      if (_labelCache.length >= WholeBrainRenderEngine._maxLabelCacheEntries) {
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

  BrainHitResult? hitTest(Offset localPos, {double zoom = 1.0}) {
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

    var bestEdgeDist = 9.0;
    BrainVizEdge? bestEdge;
    for (final e in _lastEdges) {
      final fi = _lastIdToIndex[e.fromId];
      final ti = _lastIdToIndex[e.toId];
      if (fi == null || ti == null) continue;
      if (_nodeVisible[fi] == 0 || _nodeVisible[ti] == 0) continue;
      final d = WholeBrainRenderEngine._distToSegment(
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

}
