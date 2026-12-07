import 'dart:async';
import 'dart:isolate';
import 'dart:math' as math;
import 'dart:typed_data';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/widgets.dart' show WidgetsBinding;

import 'brain_viz_models.dart';

/// Packs node positions as `[x0, y0, z0, x1, y1, z1, ...]` using a 3D
/// Barnes-Hut octree (`O(N log N)`) in a background [Isolate] via
/// [TransferableTypedData], with automatic synchronous fallback when running on
/// Web or inside widget test harnesses.
class BrainLayoutEngine {
  BrainLayoutEngine({bool? useIsolate})
    : _useIsolate = useIsolate ?? (!_isTestBinding && !kIsWeb);

  static bool get _isTestBinding {
    try {
      return WidgetsBinding.instance.runtimeType.toString().contains('Test');
    } catch (_) {
      return false;
    }
  }

  final bool _useIsolate;
  final _BarnesHutSolver _syncSolver = _BarnesHutSolver();

  Isolate? _isolate;
  ReceivePort? _receivePort;
  StreamSubscription<dynamic>? _receiveSub;
  SendPort? _isolateSendPort;
  Completer<void>? _readyCompleter;
  bool _stepInFlight = false;
  bool _disposed = false;

  int _nodeCount = 0;
  Float32List _positions = Float32List(0);
  Map<String, int> _idToIndex = const {};
  int _revision = -1;
  bool _settled = false;

  Float32List get positions => _positions;
  int get nodeCount => _nodeCount;
  Map<String, int> get idToIndex => _idToIndex;
  bool get isIsolateActive => _isolate != null && _isolateSendPort != null;
  bool get isSettled => _settled;

  void Function(Float32List positions)? onPositionsUpdated;

  /// Updates the solver with the latest graph topology and initializes Tier 0
  /// lobes on a cortical golden-angle 3D ellipsoid.
  Future<void> setTopology({
    required List<BrainVizNode> nodes,
    required List<BrainVizEdge> edges,
    int revision = 0,
  }) async {
    if (_disposed) return;

    final n = nodes.length;
    final idMap = <String, int>{};
    for (var i = 0; i < n; i++) {
      idMap[nodes[i].id] = i;
    }

    final tiers = Int32List(n);
    final lobeOwner = Int32List(n);
    final initPos = Float32List(n * 3);

    // Collect Tier 0 lobes (and create implicit lobe map by id).
    final lobeIndices = <String, int>{};
    final lobeOrder = <int>[];
    for (var i = 0; i < n; i++) {
      tiers[i] = nodes[i].tier;
      if (nodes[i].tier == 0 || nodes[i].kind == BrainVizNodeKind.lobe) {
        lobeIndices[nodes[i].id] = i;
        lobeIndices[nodes[i].lobeId] = i;
        lobeOrder.add(i);
      }
    }

    // Position Tier 0 lobes on a cortical golden-angle 3D ellipsoid.
    final lobeCount = math.max(1, lobeOrder.length);
    for (var k = 0; k < lobeOrder.length; k++) {
      final idx = lobeOrder[k];
      final node = nodes[idx];
      if (node.initialPosition != null) {
        initPos[idx * 3] = node.initialPosition!.$1;
        initPos[idx * 3 + 1] = node.initialPosition!.$2;
        initPos[idx * 3 + 2] = node.initialPosition!.$3;
      } else {
        final (x, y, z) = _corticalEllipsoidPoint(k, lobeCount, node.id);
        initPos[idx * 3] = x;
        initPos[idx * 3 + 1] = y;
        initPos[idx * 3 + 2] = z;
      }
      lobeOwner[idx] = idx;
    }

    // Preserve previous positions for existing node IDs to prevent jumps.
    final prevMap = _idToIndex;
    final prevPos = _positions;

    for (var i = 0; i < n; i++) {
      final node = nodes[i];
      if (tiers[i] == 0) continue;

      final ownerIdx =
          lobeIndices[node.lobeId] ??
          (lobeOrder.isNotEmpty ? lobeOrder.first : -1);
      lobeOwner[i] = ownerIdx;

      final prevIdx = prevMap[node.id];
      if (prevIdx != null && prevIdx * 3 + 2 < prevPos.length) {
        initPos[i * 3] = prevPos[prevIdx * 3];
        initPos[i * 3 + 1] = prevPos[prevIdx * 3 + 1];
        initPos[i * 3 + 2] = prevPos[prevIdx * 3 + 2];
      } else if (node.initialPosition != null) {
        initPos[i * 3] = node.initialPosition!.$1;
        initPos[i * 3 + 1] = node.initialPosition!.$2;
        initPos[i * 3 + 2] = node.initialPosition!.$3;
      } else {
        // Seed around owning lobe with deterministic golden-angle offset.
        final ox = ownerIdx >= 0 ? initPos[ownerIdx * 3] : 0.0;
        final oy = ownerIdx >= 0 ? initPos[ownerIdx * 3 + 1] : 0.0;
        final oz = ownerIdx >= 0 ? initPos[ownerIdx * 3 + 2] : 0.0;
        final seed = node.id.hashCode.abs();
        final radius = tiers[i] >= 2 ? 0.16 : 0.25;
        final (dx, dy, dz) = _goldenClusterOffset(
          i,
          math.max(1, n),
          seed,
          radius,
        );
        initPos[i * 3] = ox + dx;
        initPos[i * 3 + 1] = oy + dy;
        initPos[i * 3 + 2] = oz + dz;
      }
    }

    final validEdges = <(int, int)>[];
    for (final e in edges) {
      final fromIdx = idMap[e.fromId];
      final toIdx = idMap[e.toId];
      if (fromIdx != null && toIdx != null && fromIdx != toIdx) {
        validEdges.add((fromIdx, toIdx));
      }
    }
    final edgeFrom = Int32List(validEdges.length);
    final edgeTo = Int32List(validEdges.length);
    for (var i = 0; i < validEdges.length; i++) {
      edgeFrom[i] = validEdges[i].$1;
      edgeTo[i] = validEdges[i].$2;
    }

    _nodeCount = n;
    _idToIndex = idMap;
    _positions = initPos;
    _revision = revision;
    _settled = false;

    // Always run 2 quick warmup settle steps synchronously so the very first
    // painted frame is cleanly separated.
    _syncSolver.configure(
      nodeCount: n,
      tiers: tiers,
      lobeOwner: lobeOwner,
      edgeFrom: edgeFrom,
      edgeTo: edgeTo,
      initialPositions: initPos,
    );
    _syncSolver.step(dt: 0.016, iterations: 2);
    _positions = Float32List.fromList(_syncSolver.positions);
    onPositionsUpdated?.call(_positions);

    if (_useIsolate && n > 0) {
      await _ensureIsolateStarted();
      _isolateSendPort?.send(
        _IsolateTopologyMsg(
          revision: revision,
          nodeCount: n,
          tiers: tiers,
          lobeOwner: lobeOwner,
          edgeFrom: edgeFrom,
          edgeTo: edgeTo,
          positions: TransferableTypedData.fromList([
            Float32List.fromList(_positions),
          ]),
        ),
      );
    }
  }

  /// Requests one physics step (asynchronously in the background [Isolate], or
  /// synchronously in test/web fallback). No-ops once settled until topology changes.
  void requestStep({double dt = 0.016}) {
    if (_disposed || _nodeCount <= 0 || _settled) return;

    if (_useIsolate && _isolateSendPort != null) {
      if (_stepInFlight) return;
      _stepInFlight = true;
      _isolateSendPort!.send(_IsolateStepMsg(revision: _revision, dt: dt));
      return;
    }

    _settled = _syncSolver.step(dt: dt, iterations: 1);
    _positions = _syncSolver.positions;
    onPositionsUpdated?.call(_positions);
  }

  /// Runs a synchronous Barnes-Hut layout step directly (useful for
  /// deterministic benchmarks and unit tests).
  Float32List stepSync({double dt = 0.016, int iterations = 1}) {
    if (_nodeCount <= 0) return _positions;
    _settled = _syncSolver.step(dt: dt, iterations: iterations);
    _positions = _syncSolver.positions;
    onPositionsUpdated?.call(_positions);
    return _positions;
  }

  Future<void> _ensureIsolateStarted() async {
    if (_disposed) return;
    if (_isolateSendPort != null) return;
    if (_readyCompleter != null) {
      return _readyCompleter!.future;
    }
    _readyCompleter = Completer<void>();
    try {
      final rp = ReceivePort();
      _receivePort = rp;
      _receiveSub = rp.listen(_handleIsolateMessage);
      _isolate = await Isolate.spawn(
        _layoutIsolateEntry,
        rp.sendPort,
        debugName: 'BrainLayoutBarnesHutIsolate',
      );
      await _readyCompleter!.future;
    } catch (_) {
      // Automatic fallback to synchronous solver if Isolate.spawn fails.
      _teardownIsolate();
      if (!(_readyCompleter?.isCompleted ?? true)) {
        _readyCompleter?.complete();
      }
    }
  }

  void _handleIsolateMessage(dynamic message) {
    if (_disposed) return;
    if (message is SendPort) {
      _isolateSendPort = message;
      if (!(_readyCompleter?.isCompleted ?? true)) {
        _readyCompleter?.complete();
      }
      return;
    }
    if (message is _IsolateResultMsg) {
      _stepInFlight = false;
      if (message.revision != _revision) return;
      _settled = message.settled;
      final byteBuf = message.positions.materialize();
      final unpacked = byteBuf.asFloat32List();
      if (unpacked.length == _nodeCount * 3) {
        _positions = unpacked;
        onPositionsUpdated?.call(_positions);
      }
    }
  }

  void _teardownIsolate() {
    unawaited(_receiveSub?.cancel());
    _receiveSub = null;
    _receivePort?.close();
    _receivePort = null;
    _isolate?.kill(priority: Isolate.immediate);
    _isolate = null;
    _isolateSendPort = null;
    _stepInFlight = false;
  }

  void dispose() {
    _disposed = true;
    _teardownIsolate();
  }

  static (double, double, double) _corticalEllipsoidPoint(
    int index,
    int count,
    String id,
  ) {
    if (id.contains('memory')) return (-0.68, -0.22, -0.58);
    if (id.contains('relatedb') || id.contains('relate')) {
      return (0.68, -0.20, -0.56);
    }
    if (count == 1) return (0.0, 0.0, 0.0);
    final y = 1.0 - (2.0 * index + 1.0) / count;
    final ring = math.sqrt(math.max(0.0, 1.0 - y * y));
    final theta = math.pi * (3.0 - math.sqrt(5.0)) * index;
    // Cortical ellipsoid proportions: wider bilaterally (x), flatter (y), elongated (z).
    const rx = 1.05;
    const ry = 0.72;
    const rz = 0.92;
    return (rx * ring * math.cos(theta), ry * y, rz * ring * math.sin(theta));
  }

  static (double, double, double) _goldenClusterOffset(
    int index,
    int total,
    int seed,
    double radius,
  ) {
    final t = ((index + (seed % 97)) % math.max(1, total)) + 0.5;
    final denom = math.max(1, total).toDouble();
    final y = 1.0 - 2.0 * (t / denom).clamp(0.05, 0.95);
    final ring = math.sqrt(math.max(0.0, 1.0 - y * y));
    final theta = math.pi * (3.0 - math.sqrt(5.0)) * (index + seed % 31);
    return (
      radius * ring * math.cos(theta),
      radius * y,
      radius * ring * math.sin(theta),
    );
  }
}

final class _IsolateTopologyMsg {
  const _IsolateTopologyMsg({
    required this.revision,
    required this.nodeCount,
    required this.tiers,
    required this.lobeOwner,
    required this.edgeFrom,
    required this.edgeTo,
    required this.positions,
  });

  final int revision;
  final int nodeCount;
  final Int32List tiers;
  final Int32List lobeOwner;
  final Int32List edgeFrom;
  final Int32List edgeTo;
  final TransferableTypedData positions;
}

final class _IsolateStepMsg {
  const _IsolateStepMsg({required this.revision, required this.dt});

  final int revision;
  final double dt;
}

final class _IsolateResultMsg {
  const _IsolateResultMsg({
    required this.revision,
    required this.positions,
    required this.settled,
  });

  final int revision;
  final TransferableTypedData positions;
  final bool settled;
}

void _layoutIsolateEntry(SendPort mainSendPort) {
  final port = ReceivePort();
  mainSendPort.send(port.sendPort);

  final solver = _BarnesHutSolver();
  var activeRevision = -1;

  port.listen((dynamic message) {
    if (message is _IsolateTopologyMsg) {
      activeRevision = message.revision;
      final pos = message.positions.materialize().asFloat32List();
      solver.configure(
        nodeCount: message.nodeCount,
        tiers: message.tiers,
        lobeOwner: message.lobeOwner,
        edgeFrom: message.edgeFrom,
        edgeTo: message.edgeTo,
        initialPositions: pos,
      );
      return;
    }

    if (message is _IsolateStepMsg) {
      if (message.revision != activeRevision) {
        return;
      }
      final settled = solver.step(dt: message.dt, iterations: 1);
      final out = Float32List.fromList(solver.positions);
      mainSendPort.send(
        _IsolateResultMsg(
          revision: activeRevision,
          positions: TransferableTypedData.fromList([out]),
          settled: settled,
        ),
      );
    }
  });
}

/// Zero-allocation iterative 3D Barnes-Hut Octree force-directed layout solver.
///
/// Uses flat typed arrays so 5,000+ nodes step in `<4ms` without GC churn.
class _BarnesHutSolver {
  static const double _thetaSq = 0.49; // theta = 0.7
  static const double _softening = 0.004;
  static const int _maxDepth = 20;

  int _n = 0;
  bool _hasSwirlNodes = false;
  Int32List _tiers = Int32List(0);
  Int32List _lobeOwner = Int32List(0);
  Int32List _edgeFrom = Int32List(0);
  Int32List _edgeTo = Int32List(0);

  Float32List positions = Float32List(0);
  Float32List _velocities = Float32List(0);
  Float32List _forces = Float32List(0);

  // Flat Octree buffers.
  int _octCap = 0;
  int _octCount = 0;
  Float32List _octCx = Float32List(0);
  Float32List _octCy = Float32List(0);
  Float32List _octCz = Float32List(0);
  Float32List _octHalf = Float32List(0);
  Float32List _octMass = Float32List(0);
  Float32List _octComX = Float32List(0);
  Float32List _octComY = Float32List(0);
  Float32List _octComZ = Float32List(0);
  Int32List _octBody = Int32List(0);
  Int32List _octChildren = Int32List(0);

  final Int32List _stack = Int32List(512);

  void configure({
    required int nodeCount,
    required Int32List tiers,
    required Int32List lobeOwner,
    required Int32List edgeFrom,
    required Int32List edgeTo,
    required Float32List initialPositions,
  }) {
    _n = nodeCount;
    _tiers = tiers;
    _hasSwirlNodes = false;
    for (var i = 0; i < nodeCount; i++) {
      if (tiers[i] >= 2) {
        _hasSwirlNodes = true;
        break;
      }
    }
    _lobeOwner = lobeOwner;
    _edgeFrom = edgeFrom;
    _edgeTo = edgeTo;
    positions = Float32List.fromList(initialPositions);
    _velocities = Float32List(nodeCount * 3);
    _forces = Float32List(nodeCount * 3);
    _ensureOctreeCapacity(math.max(256, nodeCount * 4));
  }

  void _ensureOctreeCapacity(int requiredCap) {
    if (requiredCap <= _octCap) return;
    _octCap = requiredCap;
    _octCx = Float32List(_octCap);
    _octCy = Float32List(_octCap);
    _octCz = Float32List(_octCap);
    _octHalf = Float32List(_octCap);
    _octMass = Float32List(_octCap);
    _octComX = Float32List(_octCap);
    _octComY = Float32List(_octCap);
    _octComZ = Float32List(_octCap);
    _octBody = Int32List(_octCap);
    _octChildren = Int32List(_octCap * 8);
  }

  int _allocOctNode(double cx, double cy, double cz, double half) {
    if (_octCount >= _octCap) {
      final newCap = _octCap * 2;
      _octCx = _growFloat32(_octCx, newCap);
      _octCy = _growFloat32(_octCy, newCap);
      _octCz = _growFloat32(_octCz, newCap);
      _octHalf = _growFloat32(_octHalf, newCap);
      _octMass = _growFloat32(_octMass, newCap);
      _octComX = _growFloat32(_octComX, newCap);
      _octComY = _growFloat32(_octComY, newCap);
      _octComZ = _growFloat32(_octComZ, newCap);
      _octBody = _growInt32(_octBody, newCap);
      _octChildren = _growInt32(_octChildren, newCap * 8);
      _octCap = newCap;
    }
    final id = _octCount++;
    _octCx[id] = cx;
    _octCy[id] = cy;
    _octCz[id] = cz;
    _octHalf[id] = half;
    _octMass[id] = 0.0;
    _octComX[id] = 0.0;
    _octComY[id] = 0.0;
    _octComZ[id] = 0.0;
    _octBody[id] = -1;
    final childBase = id * 8;
    for (var c = 0; c < 8; c++) {
      _octChildren[childBase + c] = -1;
    }
    return id;
  }

  static Float32List _growFloat32(Float32List src, int newCap) {
    final dst = Float32List(newCap);
    dst.setRange(0, src.length, src);
    return dst;
  }

  static Int32List _growInt32(Int32List src, int newCap) {
    final dst = Int32List(newCap);
    dst.setRange(0, src.length, src);
    return dst;
  }

  void _buildOctree() {
    if (_n <= 0) {
      _octCount = 0;
      return;
    }

    var minX = positions[0];
    var maxX = positions[0];
    var minY = positions[1];
    var maxY = positions[1];
    var minZ = positions[2];
    var maxZ = positions[2];

    for (var i = 1; i < _n; i++) {
      final base = i * 3;
      final x = positions[base];
      final y = positions[base + 1];
      final z = positions[base + 2];
      if (x < minX) minX = x;
      if (x > maxX) maxX = x;
      if (y < minY) minY = y;
      if (y > maxY) maxY = y;
      if (z < minZ) minZ = z;
      if (z > maxZ) maxZ = z;
    }

    final span = math.max(
      0.5,
      math.max(maxX - minX, math.max(maxY - minY, maxZ - minZ)),
    );
    _octCount = 0;
    _allocOctNode(
      (minX + maxX) * 0.5,
      (minY + maxY) * 0.5,
      (minZ + maxZ) * 0.5,
      span * 0.55 + 0.05,
    );

    for (var i = 0; i < _n; i++) {
      final base = i * 3;
      _insertBody(i, positions[base], positions[base + 1], positions[base + 2]);
    }
  }

  void _insertBody(int bodyIdx, double x, double y, double z) {
    var node = 0;
    var depth = 0;
    final bodyMass = _tiers[bodyIdx] == 0
        ? 2.4
        : (_tiers[bodyIdx] == 1 ? 1.0 : 0.45);

    while (true) {
      // Update running center of mass.
      final oldMass = _octMass[node];
      final newMass = oldMass + bodyMass;
      _octComX[node] = (_octComX[node] * oldMass + x * bodyMass) / newMass;
      _octComY[node] = (_octComY[node] * oldMass + y * bodyMass) / newMass;
      _octComZ[node] = (_octComZ[node] * oldMass + z * bodyMass) / newMass;
      _octMass[node] = newMass;

      final existing = _octBody[node];
      if (existing == -1 && oldMass == 0.0) {
        // Empty leaf -> claim it.
        _octBody[node] = bodyIdx;
        return;
      }

      if (depth >= _maxDepth) {
        // Guard against coincident points: aggregate into this leaf.
        return;
      }

      if (existing >= 0) {
        // Subdivide leaf: push existing body down first.
        _octBody[node] = -2;
        final exBase = existing * 3;
        final ex = positions[exBase];
        final ey = positions[exBase + 1];
        final ez = positions[exBase + 2];
        final exOct = _octant(node, ex, ey, ez);
        final exChild = _getOrCreateChild(node, exOct);
        final exMass = _tiers[existing] == 0
            ? 2.4
            : (_tiers[existing] == 1 ? 1.0 : 0.45);
        _octMass[exChild] = exMass;
        _octComX[exChild] = ex;
        _octComY[exChild] = ey;
        _octComZ[exChild] = ez;
        _octBody[exChild] = existing;
      }

      final oct = _octant(node, x, y, z);
      node = _getOrCreateChild(node, oct);
      depth++;
    }
  }

  int _octant(int node, double x, double y, double z) {
    var oct = 0;
    if (x >= _octCx[node]) oct |= 1;
    if (y >= _octCy[node]) oct |= 2;
    if (z >= _octCz[node]) oct |= 4;
    return oct;
  }

  int _getOrCreateChild(int node, int oct) {
    final slot = node * 8 + oct;
    final existing = _octChildren[slot];
    if (existing >= 0) return existing;
    final half = _octHalf[node] * 0.5;
    final cx = _octCx[node] + ((oct & 1) != 0 ? half : -half);
    final cy = _octCy[node] + ((oct & 2) != 0 ? half : -half);
    final cz = _octCz[node] + ((oct & 4) != 0 ? half : -half);
    final child = _allocOctNode(cx, cy, cz, half);
    _octChildren[slot] = child;
    return child;
  }

  bool step({required double dt, int iterations = 1}) {
    if (_n <= 1) return true;
    final clampedDt = dt.clamp(0.004, 0.032);
    var maxSpeedSq = 0.0;

    for (var iter = 0; iter < iterations; iter++) {
      maxSpeedSq = 0.0;
      _forces.fillRange(0, _n * 3, 0.0);
      _buildOctree();

      // 1. O(N log N) Barnes-Hut repulsion for mobile nodes (Tier 1 & Tier 2).
      const repulsionK = 0.012;
      for (var i = 0; i < _n; i++) {
        if (_tiers[i] == 0) continue; // Lobes keep cortical ellipsoid slots.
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
          final distSq = dx * dx + dy * dy + dz * dz + _softening;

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
            if (size * size < _thetaSq * distSq) {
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

        // 2. Owning Lobe attraction + Tier 2 constellation orbit.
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

          // Gentle tangential constellation swirl for Tier 2 Memory/RelateDB.
          if (_tiers[i] >= 2) {
            fx += -rz * 0.55;
            fz += rx * 0.55;
          }
        } else {
          // Gentle containment toward cortical origin.
          fx -= px * 0.35;
          fy -= py * 0.35;
          fz -= pz * 0.35;
        }

        _forces[base] += fx;
        _forces[base + 1] += fy;
        _forces[base + 2] += fz;
      }

      // 3. Edge spring attraction.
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

      // 4. Integrate velocities & positions with damping and stability clamp.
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
