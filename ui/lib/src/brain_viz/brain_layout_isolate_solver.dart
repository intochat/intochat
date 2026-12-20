part of 'brain_layout_isolate.dart';

class _BarnesHutSolver {
  static const double _thetaSq = 0.49;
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
      final oldMass = _octMass[node];
      final newMass = oldMass + bodyMass;
      _octComX[node] = (_octComX[node] * oldMass + x * bodyMass) / newMass;
      _octComY[node] = (_octComY[node] * oldMass + y * bodyMass) / newMass;
      _octComZ[node] = (_octComZ[node] * oldMass + z * bodyMass) / newMass;
      _octMass[node] = newMass;

      final existing = _octBody[node];
      if (existing == -1 && oldMass == 0.0) {
        _octBody[node] = bodyIdx;
        return;
      }

      if (depth >= _maxDepth) {
        return;
      }

      if (existing >= 0) {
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
}
