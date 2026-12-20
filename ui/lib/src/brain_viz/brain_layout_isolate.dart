import 'dart:async';
import 'dart:isolate';
import 'dart:math' as math;
import 'dart:typed_data';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/widgets.dart' show WidgetsBinding;

import 'brain_viz_models.dart';

part 'brain_layout_isolate_worker.dart';
part 'brain_layout_isolate_solver.dart';
part 'brain_layout_isolate_solver_step.dart';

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

