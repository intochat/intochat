part of 'brain_layout_isolate.dart';

extension _BarnesHutSolverStep on _BarnesHutSolver {
  bool step({required double dt, int iterations = 1}) {
    if (_n <= 1) return true;
    final clampedDt = dt.clamp(0.004, 0.032);
    var maxSpeedSq = 0.0;

    for (var iter = 0; iter < iterations; iter++) {
      maxSpeedSq = 0.0;
      _forces.fillRange(0, _n * 3, 0.0);
      _buildOctree();

      const repulsionK = 0.012;
      for (var i = 0; i < _n; i++) {
        if (_tiers[i] == 0) continue;
        final base = i * 3;
        final px = positions[base];
        final py = positions[base + 1];
        final pz = positions[base + 2];

        var fx = 0.0;
        var fy = 0.0;
        var fz = 0.0;

        var sp = 0;
        _stack[sp++] = 0;

        while (sp > 0) {
          final oct = _stack[--sp];
          final m = _octMass[oct];
          if (m <= 0.0) continue;

          final dx = _octComX[oct] - px;
          final dy = _octComY[oct] - py;
          final dz = _octComZ[oct] - pz;
          final distSq =
              dx * dx + dy * dy + dz * dz + _BarnesHutSolver._softening;

          final body = _octBody[oct];
          if (body >= 0) {
            if (body != i) {
              final invDist = 1.0 / math.sqrt(distSq);
              final f = -repulsionK * m * invDist * invDist * invDist;
              fx += dx * f;
              fy += dy * f;
              fz += dz * f;
            }
          } else {
            final size = _octHalf[oct] * 2.0;
            if (size * size < _BarnesHutSolver._thetaSq * distSq) {
              final invDist = 1.0 / math.sqrt(distSq);
              final f = -repulsionK * m * invDist * invDist * invDist;
              fx += dx * f;
              fy += dy * f;
              fz += dz * f;
            } else {
              final childBase = oct * 8;
              for (var c = 0; c < 8; c++) {
                final child = _octChildren[childBase + c];
                if (child >= 0 && sp < _stack.length) {
                  _stack[sp++] = child;
                }
              }
            }
          }
        }

        final owner = _lobeOwner[i];
        if (owner >= 0 && owner != i) {
          final oBase = owner * 3;
          final ox = positions[oBase];
          final oy = positions[oBase + 1];
          final oz = positions[oBase + 2];
          final rx = px - ox;
          final ry = py - oy;
          final rz = pz - oz;
          final dist = math.sqrt(rx * rx + ry * ry + rz * rz + 1e-6);

          final targetRadius = _tiers[i] >= 2 ? 0.17 : 0.28;
          final pull = _tiers[i] >= 2 ? 4.8 : 3.2;
          final radialError = dist - targetRadius;
          final radialF = -pull * radialError / dist;
          fx += rx * radialF;
          fy += ry * radialF;
          fz += rz * radialF;

          if (_tiers[i] >= 2) {
            fx += -rz * 0.55;
            fz += rx * 0.55;
          }
        } else {
          fx -= px * 0.35;
          fy -= py * 0.35;
          fz -= pz * 0.35;
        }

        _forces[base] += fx;
        _forces[base + 1] += fy;
        _forces[base + 2] += fz;
      }

      const springK = 1.4;
      for (var e = 0; e < _edgeFrom.length; e++) {
        final a = _edgeFrom[e];
        final b = _edgeTo[e];
        final aBase = a * 3;
        final bBase = b * 3;
        final dx = positions[bBase] - positions[aBase];
        final dy = positions[bBase + 1] - positions[aBase + 1];
        final dz = positions[bBase + 2] - positions[aBase + 2];
        final dist = math.sqrt(dx * dx + dy * dy + dz * dz + 1e-6);
        final sameLobe = _lobeOwner[a] == _lobeOwner[b];
        final rest = sameLobe ? 0.20 : 0.55;
        final mag = springK * (dist - rest) / dist;
        final sx = dx * mag;
        final sy = dy * mag;
        final sz = dz * mag;
        if (_tiers[a] != 0) {
          _forces[aBase] += sx;
          _forces[aBase + 1] += sy;
          _forces[aBase + 2] += sz;
        }
        if (_tiers[b] != 0) {
          _forces[bBase] -= sx;
          _forces[bBase + 1] -= sy;
          _forces[bBase + 2] -= sz;
        }
      }

      const damping = 0.80;
      const maxDelta = 0.06;
      final maxSpeed = maxDelta / clampedDt;
      final maxSpeedLimitSq = maxSpeed * maxSpeed;
      for (var i = 0; i < _n; i++) {
        if (_tiers[i] == 0) continue;
        final base = i * 3;
        var vx = (_velocities[base] + _forces[base] * clampedDt) * damping;
        var vy =
            (_velocities[base + 1] + _forces[base + 1] * clampedDt) * damping;
        var vz =
            (_velocities[base + 2] + _forces[base + 2] * clampedDt) * damping;

        var speedSq = vx * vx + vy * vy + vz * vz;
        if (speedSq > maxSpeedLimitSq && speedSq > 1e-12) {
          final scale = maxSpeed / math.sqrt(speedSq);
          vx *= scale;
          vy *= scale;
          vz *= scale;
          speedSq = maxSpeedLimitSq;
        }
        if (speedSq > maxSpeedSq) maxSpeedSq = speedSq;

        _velocities[base] = vx;
        _velocities[base + 1] = vy;
        _velocities[base + 2] = vz;

        positions[base] += vx * clampedDt;
        positions[base + 1] += vy * clampedDt;
        positions[base + 2] += vz * clampedDt;
      }
    }
    return !_hasSwirlNodes && maxSpeedSq < 1e-7;
  }
}
