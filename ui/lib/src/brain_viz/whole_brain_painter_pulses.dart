part of 'whole_brain_painter.dart';

extension _WholeBrainRenderEnginePulses on WholeBrainRenderEngine {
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

      for (var s = 0; s <= WholeBrainRenderEngine._cometSegments; s++) {
        final u = s / WholeBrainRenderEngine._cometSegments;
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

        if (s == WholeBrainRenderEngine._cometSegments) {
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

          final halfW0 =
              (0.8 + (s - 1) / WholeBrainRenderEngine._cometSegments * 2.8) *
              invW;
          final halfW1 = (0.8 + u * 2.8) * invW;
          final a0 =
              (((s - 1) / WholeBrainRenderEngine._cometSegments) * baseAlpha)
                  .clamp(0.0, 1.0);
          final a1 = (u * baseAlpha).clamp(0.0, 1.0);
          final c0 = color.withValues(alpha: a0).toARGB32();
          final c1 = color.withValues(alpha: a1).toARGB32();

          if (triVertCount + 6 > _cometTriColors.length) {
            final nextVerts = _cometTriColors.length * 2;
            _cometTriVerts = WholeBrainRenderEngine._growFloat32(
              _cometTriVerts,
              nextVerts * 2,
            );
            _cometTriColors = WholeBrainRenderEngine._growInt32(
              _cometTriColors,
              nextVerts,
            );
          }

          final vOff = triVertCount * 2;
          _cometTriVerts[vOff] = prevSx + prevNx * halfW0;
          _cometTriVerts[vOff + 1] = prevSy + prevNy * halfW0;
          _cometTriColors[triVertCount] = c0;

          _cometTriVerts[vOff + 2] = prevSx - prevNx * halfW0;
          _cometTriVerts[vOff + 3] = prevSy - prevNy * halfW0;
          _cometTriColors[triVertCount + 1] = c0;

          _cometTriVerts[vOff + 4] = sx + nx * halfW1;
          _cometTriVerts[vOff + 5] = sy + ny * halfW1;
          _cometTriColors[triVertCount + 2] = c1;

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
          arr = WholeBrainRenderEngine._growFloat32(arr, arr.length * 2);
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
}
