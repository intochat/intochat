import 'dart:typed_data';

import 'brain_viz_models.dart';

/// Preallocated fixed-capacity ring pool (`RingPool`) storing in-flight 3D
/// Bezier signal comets without heap allocation on spawn, tick, or camera orbit.
///
/// **Invariant:** Camera orbit, pan, and zoom NEVER clear or reset this pool.
class ActivePulsePool {
  ActivePulsePool({this.capacity = defaultCapacity})
    : fromIndices = Int32List(capacity),
      toIndices = Int32List(capacity),
      startTimeMs = Float64List(capacity),
      durationMs = Float32List(capacity),
      progressValues = Float32List(capacity),
      kindIndices = Uint8List(capacity),
      isErrorFlags = Uint8List(capacity),
      activeFlags = Uint8List(capacity),
      traceIds = List<String?>.filled(capacity, null),
      flightIds = List<String?>.filled(capacity, null),
      signalNames = List<String?>.filled(capacity, null);

  static const int defaultCapacity = 2048;

  final int capacity;
  final Int32List fromIndices;
  final Int32List toIndices;
  final Float64List startTimeMs;
  final Float32List durationMs;
  final Float32List progressValues;
  final Uint8List kindIndices;
  final Uint8List isErrorFlags;
  final Uint8List activeFlags;
  final List<String?> traceIds;
  final List<String?> flightIds;
  final List<String?> signalNames;

  int _writeHead = 0;
  int _activeCount = 0;

  int get activeCount => _activeCount;

  /// Spawns a new comet into the ring buffer, overwriting the oldest slot if
  /// full without any heap allocations.
  int spawn({
    required int fromIndex,
    required int toIndex,
    required BrainActivityKind kind,
    required double startMs,
    double flightDurationMs = 850.0,
    bool isError = false,
    String? traceId,
    String? flightId,
    String? signalName,
  }) {
    final slot = _writeHead;
    _writeHead = (_writeHead + 1) % capacity;

    if (activeFlags[slot] == 0) {
      _activeCount++;
    }

    fromIndices[slot] = fromIndex;
    toIndices[slot] = toIndex;
    startTimeMs[slot] = startMs;
    durationMs[slot] = flightDurationMs > 30.0 ? flightDurationMs : 30.0;
    progressValues[slot] = 0.0;
    kindIndices[slot] = kind.index;
    isErrorFlags[slot] = isError ? 1 : 0;
    activeFlags[slot] = 1;
    traceIds[slot] = traceId;
    flightIds[slot] = flightId;
    signalNames[slot] = signalName;
    return slot;
  }

  /// Advances all active pulses to [nowMs] and deactivates completed comets.
  void advance(double nowMs) {
    var live = 0;
    for (var i = 0; i < capacity; i++) {
      if (activeFlags[i] == 0) continue;
      final elapsed = nowMs - startTimeMs[i];
      final dur = durationMs[i];
      if (elapsed < 0.0) {
        progressValues[i] = 0.0;
        live++;
      } else if (elapsed >= dur) {
        activeFlags[i] = 0;
        progressValues[i] = 1.0;
      } else {
        progressValues[i] = (elapsed / dur).clamp(0.0, 1.0);
        live++;
      }
    }
    _activeCount = live;
  }

  /// Remaps existing node indices when topology changes without dropping
  /// still-valid in-flight pulses.
  void remapNodeIndices(
    List<String> oldIdsByIndex,
    Map<String, int> newIdToIndex,
  ) {
    var live = 0;
    for (var i = 0; i < capacity; i++) {
      if (activeFlags[i] == 0) continue;
      final oldFrom = fromIndices[i];
      final oldTo = toIndices[i];
      if (oldFrom < 0 ||
          oldFrom >= oldIdsByIndex.length ||
          oldTo < 0 ||
          oldTo >= oldIdsByIndex.length) {
        activeFlags[i] = 0;
        continue;
      }
      final newFrom = newIdToIndex[oldIdsByIndex[oldFrom]];
      final newTo = newIdToIndex[oldIdsByIndex[oldTo]];
      if (newFrom == null || newTo == null) {
        activeFlags[i] = 0;
        continue;
      }
      fromIndices[i] = newFrom;
      toIndices[i] = newTo;
      live++;
    }
    _activeCount = live;
  }

  /// Clears all active slots (used when switching between live & scrubbed
  /// replay frames, never during camera orbit/pan/zoom).
  void clear() {
    activeFlags.fillRange(0, capacity, 0);
    _activeCount = 0;
  }
}
