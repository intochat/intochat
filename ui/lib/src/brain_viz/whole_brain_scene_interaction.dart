part of 'whole_brain_scene.dart';

extension _WholeBrainSceneInteraction on WholeBrainSceneState {
  void _jumpToLive() {
    _rebuild(() {
      _isLive = true;
      _isPlaying = true;
      _scrubOffsetSec = 0.0;
      _pulsePool.clear();
    });
  }

  void _handleHover(Offset localPos) {
    if (!widget.interactive) return;
    final hit = _renderEngine.hitTest(localPos, zoom: _camera.zoom);
    final nextHover = hit?.elementId;
    if (nextHover != _hoveredId) {
      _rebuild(() => _hoveredId = nextHover);
    }
  }

  Future<void> _handleTapUp(TapUpDetails details) async {
    if (!widget.interactive) return;
    final hit = _renderEngine.hitTest(
      details.localPosition,
      zoom: _camera.zoom,
    );

    if (hit == null) {
      if (_selectedId != null ||
          _highlightedTraceId != null ||
          _inspection != null) {
        _rebuild(() {
          _selectedId = null;
          _highlightedTraceId = null;
          _inspection = null;
          _rotationPausedByUser = false;
        });
      }
      return;
    }

    var traceId = hit.traceId;
    if (traceId.isEmpty) {
      for (var i = _flightHistory.length - 1; i >= 0; i--) {
        final f = _flightHistory[i];
        if (f.fromId == hit.elementId ||
            f.toId == hit.elementId ||
            f.edgeId == hit.elementId) {
          traceId = f.traceId;
          break;
        }
      }
    }

    _rebuild(() {
      _selectedId = hit.elementId;
      _highlightedTraceId = traceId.isNotEmpty ? traceId : null;
      _rotationPausedByUser = true;
      _inspectionLoading = true;
    });

    if (hit.node != null) {
      widget.onSelectNode?.call(hit.node!);
    }
    widget.onSelectElement?.call(hit);

    final seq = ++_inspectSeq;
    BrainElementInspection inspection;
    if (widget.dataSource != null) {
      try {
        inspection = await widget.dataSource!.inspectElement(
          elementId: hit.elementId,
          elementKind: hit.elementKind,
          traceId: traceId,
        );
      } catch (_) {
        inspection = _fallbackInspection(hit, traceId);
      }
    } else {
      inspection = _fallbackInspection(hit, traceId);
    }

    if (!mounted || seq != _inspectSeq) return;
    _rebuild(() {
      _inspectionLoading = false;
      _inspection = inspection;
      if (inspection.traceId.isNotEmpty) {
        _highlightedTraceId = inspection.traceId;
      }
    });
    widget.onInspectElement?.call(inspection);
  }

  BrainElementInspection _fallbackInspection(
    BrainHitResult hit,
    String traceId,
  ) {
    final node = hit.node;
    final matching = _flightHistory
        .where(
          (f) =>
              (traceId.isNotEmpty && f.traceId == traceId) ||
              f.fromId == hit.elementId ||
              f.toId == hit.elementId ||
              f.edgeId == hit.elementId,
        )
        .take(24)
        .toList(growable: false);

    return BrainElementInspection(
      elementId: hit.elementId,
      elementKind: hit.elementKind,
      title: node?.label ?? hit.edge?.signalAlias ?? hit.elementId,
      neuronUri: node?.neuronUri ?? '',
      lobeId: node?.lobeId ?? '',
      traceId: traceId,
      redactedStateJson:
          '{\n  "id": "${hit.elementId}",\n  "kind": "${hit.elementKind}",\n  "status": "${node?.status ?? 'active'}",\n  "knotModality": "${node?.knotModality ?? ''}",\n  "isStablePattern": ${node?.isStablePattern ?? false}\n}',
      signalPayloadJson:
          matching.isNotEmpty && matching.last.payloadPreview.isNotEmpty
          ? matching.last.payloadPreview
          : '{}',
      causalHops: [
        for (var i = 0; i < matching.length; i++)
          BrainCausalHop(
            hopIndex: i,
            traceId: matching[i].traceId,
            sourceId: matching[i].fromId,
            targetId: matching[i].toId,
            kind: matching[i].kind,
            signalOrMethod: matching[i].signalName,
            timestampMs: matching[i].timestampMs,
            durationMs: matching[i].latencyMs > 0
                ? matching[i].latencyMs
                : matching[i].durationMs.toDouble(),
            isError: matching[i].isError,
            payloadJson: matching[i].payloadPreview,
          ),
      ],
    );
  }

}
