part of 'whole_brain_scene.dart';

extension _WholeBrainSceneStream on WholeBrainSceneState {
  void _onCameraChanged() {
    final nextTier = widget.compact
        ? BrainSemanticZoomTier.meso
        : BrainSemanticZoomTier.fromZoom(_camera.zoom);
    if (!widget.compact &&
        nextTier == BrainSemanticZoomTier.micro &&
        !_includeTier2) {
      _includeTier2 = true;
      _subscribeStream();
    }
    _zoomTier.value = nextTier;
  }

  void _subscribeStream() {
    final source = widget.dataSource;
    if (source == null) {
      unawaited(_streamSub?.cancel());
      _streamSub = null;
      _subscribedSource = null;
      return;
    }
    if (identical(source, _subscribedSource) && _streamSub != null) {
      unawaited(_streamSub?.cancel());
    }
    _subscribedSource = source;
    _streamSub = source
        .streamActivity(includeTier2: _includeTier2, replaySeconds: 60)
        .listen(_onFrame, onError: (Object _) {});
  }

  void _onFrame(BrainVizFrame frame) {
    if (!mounted) return;
    var needsRebuild = false;

    if (frame.snapshot != null) {
      _applySnapshot(frame.snapshot!);
      needsRebuild = true;
    }
    if (frame.delta != null) {
      _applyDelta(frame.delta!);
      needsRebuild = true;
    }
    if (frame.serverTimeMs > _latestServerMs) {
      _latestServerMs = frame.serverTimeMs.toDouble();
    }
    if (frame.flights.isNotEmpty) {
      _ingestFlights(frame.flights);
      needsRebuild = true;
    }

    if (needsRebuild) {
      _rebuild(() {});
    }
  }

  void _applySnapshot(BrainVizSnapshot snapshot) {
    final prevIds = [for (final n in _nodes) n.id];
    _nodes = List<BrainVizNode>.unmodifiable(snapshot.nodes);
    _edges = List<BrainVizEdge>.unmodifiable(snapshot.edges);
    _nodeById
      ..clear()
      ..addEntries(_nodes.map((n) => MapEntry(n.id, n)));
    _edgeById
      ..clear()
      ..addEntries(_edges.map((e) => MapEntry(e.id, e)));
    _revision = snapshot.revision;
    if (snapshot.observatory != null) {
      _observatory = snapshot.observatory;
    }
    if (snapshot.timestampMs > _latestServerMs) {
      _latestServerMs = snapshot.timestampMs.toDouble();
    }

    unawaited(
      _layoutEngine
          .setTopology(nodes: _nodes, edges: _edges, revision: _revision)
          .then((_) {
            _pulsePool.remapNodeIndices(prevIds, _layoutEngine.idToIndex);
          }),
    );

    if (snapshot.recentFlights.isNotEmpty) {
      _ingestFlights(snapshot.recentFlights);
    }
  }

  void _applyDelta(BrainVizTopologyDelta delta) {
    final prevIds = [for (final n in _nodes) n.id];

    for (final id in delta.removedNodeIds) {
      _nodeById.remove(id);
    }
    for (final n in delta.addedNodes) {
      _nodeById[n.id] = n;
    }
    for (final n in delta.updatedNodes) {
      _nodeById[n.id] = n;
    }

    for (final id in delta.removedEdgeIds) {
      _edgeById.remove(id);
    }
    for (final e in delta.addedEdges) {
      _edgeById[e.id] = e;
    }

    _nodes = List<BrainVizNode>.unmodifiable(_nodeById.values);
    _edges = List<BrainVizEdge>.unmodifiable(_edgeById.values);
    _revision = delta.revision;
    if (delta.observatory != null) {
      _observatory = delta.observatory;
    }
    if (delta.timestampMs > _latestServerMs) {
      _latestServerMs = delta.timestampMs.toDouble();
    }

    unawaited(
      _layoutEngine
          .setTopology(nodes: _nodes, edges: _edges, revision: _revision)
          .then((_) {
            _pulsePool.remapNodeIndices(prevIds, _layoutEngine.idToIndex);
          }),
    );
  }

  void _ingestFlights(List<BrainSignalFlight> flights) {
    final nowMs = DateTime.now().millisecondsSinceEpoch.toDouble();
    var maxTs = _latestServerMs > 0 ? _latestServerMs : nowMs;
    final idMap = _layoutEngine.idToIndex;

    for (final f in flights) {
      _flightHistory.add(f);
      if (f.timestampMs > maxTs) maxTs = f.timestampMs.toDouble();
      if (_isLive) {
        final fi = idMap[f.fromId];
        final ti = idMap[f.toId];
        if (fi != null && ti != null) {
          _pulsePool.spawn(
            fromIndex: fi,
            toIndex: ti,
            kind: f.kind,
            startMs: nowMs,
            flightDurationMs: math.max(250.0, f.durationMs.toDouble()),
            isError: f.isError,
            traceId: f.traceId,
            flightId: f.id,
            signalName: f.signalName,
          );
        }
      }
    }

    _latestServerMs = maxTs;
    final cutoff = maxTs - WholeBrainSceneState._replayWindowMs;
    _flightHistory.removeWhere((f) => f.timestampMs < cutoff);
    if (_flightHistory.length > 4096) {
      _flightHistory.removeRange(0, _flightHistory.length - 4096);
    }
  }

  void _onTick(Duration elapsed) {
    final dtSec = _lastTickElapsed == Duration.zero
        ? 0.016
        : ((elapsed - _lastTickElapsed).inMicroseconds / 1e6).clamp(
            0.001,
            0.05,
          );
    _lastTickElapsed = elapsed;
    _renderEngine.pulsePhase = (elapsed.inMilliseconds % 1600) / 1600.0;

    if (widget.autoRotate && !_rotationPausedByUser && _isPlaying) {
      _camera.orbit(deltaYaw: dtSec * 0.16);
    }

    if (_isPlaying) {
      _layoutEngine.requestStep(dt: dtSec);
    }

    if (_isLive) {
      _pulsePool.advance(DateTime.now().millisecondsSinceEpoch.toDouble());
    } else {
      if (_isPlaying) {
        _scrubOffsetSec = (_scrubOffsetSec + dtSec).clamp(-60.0, 0.0);
        if (_scrubOffsetSec >= -0.02) {
          _jumpToLive();
          return;
        }
      }
      _evaluateScrubbedPulses();
    }

    _camera.markFrameDirty();
  }

  void _evaluateScrubbedPulses() {
    final anchor = _latestServerMs > 0
        ? _latestServerMs
        : DateTime.now().millisecondsSinceEpoch.toDouble();
    final playheadMs = anchor + _scrubOffsetSec * 1000.0;
    if ((playheadMs - _lastReplayEvalMs).abs() < 16.0 && !_isPlaying) {
      return;
    }
    _lastReplayEvalMs = playheadMs;

    _pulsePool.clear();
    final idMap = _layoutEngine.idToIndex;
    for (final f in _flightHistory) {
      final start = f.timestampMs.toDouble();
      final dur = math.max(250.0, f.durationMs.toDouble());
      if (playheadMs >= start && playheadMs <= start + dur) {
        final fi = idMap[f.fromId];
        final ti = idMap[f.toId];
        if (fi != null && ti != null) {
          _pulsePool.spawn(
            fromIndex: fi,
            toIndex: ti,
            kind: f.kind,
            startMs: start,
            flightDurationMs: dur,
            isError: f.isError,
            traceId: f.traceId,
            flightId: f.id,
            signalName: f.signalName,
          );
        }
      }
    }
    _pulsePool.advance(playheadMs);
    _camera.markFrameDirty();
  }

}
