import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:flutter/scheduler.dart';
import 'package:flutter/services.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../primitives/primitives.dart';
import '../theme/colors/ui_colors.dart';
import '../theme/tokens/ui_shadows.dart';
import '../theme/mix/ui_theme.dart';
import '../theme/tokens/ui_tokens.dart';
import 'active_pulse_pool.dart';
import 'brain_inspector_drawer.dart';
import 'brain_layout_isolate.dart';
import 'brain_viz_models.dart';
import 'brain_viz_theme.dart';
import 'whole_brain_painter.dart';
import 'whole_brain_render_box.dart';

/// 60–120fps GPU-batched 3D Whole-Brain Observatory scene with:
/// - Background `Isolate` 3D Barnes-Hut layout (`O(N log N)`)
/// - 3-tier semantic zoom (`Macro` / `Meso` / `Micro` auto-requesting Tier 2)
/// - 60-second timeline scrubber with live replay of `BrainSignalFlight` history
/// - Click-to-inspect causal trace highlighting + slide-over [BrainInspectorDrawer]
/// - Clean `compact: true` mode for compact `AppBrainPopover` windows.
class WholeBrainScene extends StatefulWidget {
  const WholeBrainScene({
    super.key,
    this.dataSource,
    this.initialSnapshot,
    this.controller,
    this.compact = false,
    this.showTimeline,
    this.showHud,
    this.showInspector,
    this.interactive = true,
    this.autoRotate = true,
    this.initialZoom = 1.0,
    this.ambientOpacity = 1.0,
    this.shaderMode,
    this.selectedElementId,
    this.activeTraceId,
    this.onSelectNode,
    this.onSelectElement,
    this.onInspectElement,
    this.useLayoutIsolate,
  });

  final BrainTelemetryDataSource? dataSource;
  final BrainVizSnapshot? initialSnapshot;
  final WholeBrainSceneController? controller;
  final bool compact;
  final bool? showTimeline;
  final bool? showHud;
  final bool? showInspector;
  final bool interactive;
  final bool autoRotate;
  final double initialZoom;
  final double ambientOpacity;
  final IcBrainShaderMode? shaderMode;
  final String? selectedElementId;
  final String? activeTraceId;
  final ValueChanged<BrainVizNode>? onSelectNode;
  final ValueChanged<BrainHitResult>? onSelectElement;
  final ValueChanged<BrainElementInspection>? onInspectElement;
  final bool? useLayoutIsolate;

  @override
  State<WholeBrainScene> createState() => WholeBrainSceneState();
}

class WholeBrainSceneState extends State<WholeBrainScene>
    with SingleTickerProviderStateMixin {
  static const int _replayWindowMs = 60 * 1000;

  late final WholeBrainSceneController _ownController;
  late final BrainLayoutEngine _layoutEngine;
  late final ValueNotifier<BrainSemanticZoomTier> _zoomTier;
  final WholeBrainRenderEngine _renderEngine = WholeBrainRenderEngine();
  final ActivePulsePool _pulsePool = ActivePulsePool();

  Ticker? _ticker;
  Duration _lastTickElapsed = Duration.zero;

  StreamSubscription<BrainVizFrame>? _streamSub;
  BrainTelemetryDataSource? _subscribedSource;
  bool _includeTier2 = false;

  List<BrainVizNode> _nodes = const [];
  List<BrainVizEdge> _edges = const [];
  final Map<String, BrainVizNode> _nodeById = {};
  final Map<String, BrainVizEdge> _edgeById = {};
  final List<BrainSignalFlight> _flightHistory = [];
  int _revision = 0;
  BrainVizObservatorySummary? _observatory;

  // Timeline scrubber state (`0.0` = Live, `-60.0 .. 0.0` = Replay offset in s).
  bool _isLive = true;
  bool _isPlaying = true;
  double _scrubOffsetSec = 0.0;
  double _latestServerMs = 0.0;
  double _lastReplayEvalMs = -1.0;

  // Selection, hover, trace & inspector drawer state.
  String? _selectedId;
  String? _hoveredId;
  String? _highlightedTraceId;
  BrainElementInspection? _inspection;
  bool _inspectionLoading = false;
  int _inspectSeq = 0;

  // Gesture tracking.
  Offset? _lastFocalPoint;
  double _zoomAtScaleStart = 1.0;
  bool _rotationPausedByUser = false;

  WholeBrainSceneController get _camera => widget.controller ?? _ownController;

  bool get _isTestBinding =>
      WidgetsBinding.instance.runtimeType.toString().contains('Test');

  bool get _effectiveShowTimeline => widget.showTimeline ?? !widget.compact;

  bool get _effectiveShowHud => widget.showHud ?? !widget.compact;

  bool get _effectiveShowInspector => widget.showInspector ?? !widget.compact;

  @override
  void initState() {
    super.initState();
    _ownController = WholeBrainSceneController(initialZoom: widget.initialZoom);
    _layoutEngine = BrainLayoutEngine(useIsolate: widget.useLayoutIsolate);
    _layoutEngine.onPositionsUpdated = (_) {
      if (mounted) _camera.markFrameDirty();
    };
    _selectedId = widget.selectedElementId;
    _highlightedTraceId = widget.activeTraceId;
    final initialTier = BrainSemanticZoomTier.fromZoom(_camera.zoom);
    _includeTier2 = initialTier == BrainSemanticZoomTier.micro;
    _zoomTier = ValueNotifier<BrainSemanticZoomTier>(
      widget.compact ? BrainSemanticZoomTier.meso : initialTier,
    );

    _camera.addListener(_onCameraChanged);

    if (widget.initialSnapshot != null) {
      _applySnapshot(widget.initialSnapshot!);
    }

    _subscribeStream();

    if (!_isTestBinding) {
      _ticker = createTicker(_onTick)..start();
    }
  }

  @override
  void didUpdateWidget(WholeBrainScene oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.controller != widget.controller) {
      (oldWidget.controller ?? _ownController).removeListener(_onCameraChanged);
      _camera.addListener(_onCameraChanged);
      _onCameraChanged();
    } else if (oldWidget.compact != widget.compact) {
      _onCameraChanged();
    }
    if (oldWidget.selectedElementId != widget.selectedElementId) {
      _selectedId = widget.selectedElementId;
    }
    if (oldWidget.activeTraceId != widget.activeTraceId) {
      _highlightedTraceId = widget.activeTraceId;
    }
    if (!identical(oldWidget.dataSource, widget.dataSource)) {
      _subscribeStream();
    }
    if (widget.initialSnapshot != null &&
        !identical(oldWidget.initialSnapshot, widget.initialSnapshot) &&
        widget.dataSource == null) {
      _applySnapshot(widget.initialSnapshot!);
    }
  }

  @override
  void dispose() {
    _ticker?.dispose();
    unawaited(_streamSub?.cancel());
    _camera.removeListener(_onCameraChanged);
    _zoomTier.dispose();
    _ownController.dispose();
    _layoutEngine.dispose();
    super.dispose();
  }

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
      // Re-subscribe only when Tier 2 upgrade is triggered.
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
      setState(() {});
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
    final cutoff = maxTs - _replayWindowMs;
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

  void _jumpToLive() {
    setState(() {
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
      setState(() => _hoveredId = nextHover);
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
        setState(() {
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

    setState(() {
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
    setState(() {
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

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final palette = BrainVizPalette.fromColors(c);
    final effectiveShader = widget.shaderMode ?? c.preset.defaultShaderMode;

    final canvasLayer = MouseRegion(
      onHover: widget.interactive ? (e) => _handleHover(e.localPosition) : null,
      onExit: (_) {
        if (_hoveredId != null) setState(() => _hoveredId = null);
      },
      cursor: _hoveredId != null
          ? SystemMouseCursors.click
          : (widget.interactive ? SystemMouseCursors.grab : MouseCursor.defer),
      child: Listener(
        onPointerSignal: widget.interactive
            ? (event) {
                if (event is PointerScrollEvent && event.scrollDelta.dy != 0) {
                  _camera.zoomBy(event.scrollDelta.dy < 0 ? 1.12 : 0.89);
                }
              }
            : null,
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTapUp: _handleTapUp,
          onScaleStart: widget.interactive
              ? (details) {
                  _lastFocalPoint = details.localFocalPoint;
                  _zoomAtScaleStart = _camera.zoom;
                }
              : null,
          onScaleUpdate: widget.interactive
              ? (details) {
                  final delta =
                      details.localFocalPoint -
                      (_lastFocalPoint ?? details.localFocalPoint);
                  _lastFocalPoint = details.localFocalPoint;

                  if ((details.scale - 1.0).abs() > 0.01) {
                    _camera.setZoom(_zoomAtScaleStart * details.scale);
                  }
                  final shiftDown = HardwareKeyboard.instance.isShiftPressed;
                  if (shiftDown) {
                    _camera.panBy(delta);
                  } else {
                    _camera.orbit(
                      deltaYaw: delta.dx * 0.0085,
                      deltaPitch: delta.dy * 0.0075,
                    );
                  }
                }
              : null,
          child: WholeBrainRenderBox(
            controller: _camera,
            engine: _renderEngine,
            palette: palette,
            shaderMode: effectiveShader,
            nodes: _nodes,
            edges: _edges,
            positions: _layoutEngine.positions,
            idToIndex: _layoutEngine.idToIndex,
            pulsePool: _pulsePool,
            compact: widget.compact,
            selectedElementId: _selectedId,
            hoveredElementId: _hoveredId,
            highlightedTraceId: _highlightedTraceId,
          ),
        ),
      ),
    );

    final body = LayoutBuilder(
      builder: (context, constraints) {
        final narrowInspector =
            constraints.hasBoundedWidth && constraints.maxWidth < 720;
        final inspectorOpen =
            _inspection != null && _effectiveShowInspector && !widget.compact;
        return Stack(
          fit: StackFit.expand,
          children: [
            canvasLayer,
            if (_effectiveShowHud && !widget.compact)
              Positioned(
                left: 16,
                right: inspectorOpen && !narrowInspector ? 404 : 16,
                top: 14,
                child: IgnorePointer(
                  child: Wrap(
                    spacing: 8,
                    runSpacing: 6,
                    crossAxisAlignment: WrapCrossAlignment.center,
                    children: [
                      Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 8,
                          vertical: 4,
                        ),
                        decoration: BoxDecoration(
                          color: c.surfaceCard.withValues(alpha: 0.9),
                          borderRadius: BorderRadius.circular(tokens.pill),
                          border: Border.all(color: c.borderHairline),
                        ),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            UiLottie(
                              asset: 'assets/lottie/brain_resonance.json',
                              width: 16,
                              height: 16,
                              fallbackIcon: 'orbit',
                              fallbackColor: c.accent,
                            ),
                            const SizedBox(width: 6),
                            ValueListenableBuilder<BrainSemanticZoomTier>(
                              valueListenable: _zoomTier,
                              builder: (_, lod, _) => Text(
                                lod.label.toUpperCase(),
                                style: UiType.tabularStyle(
                                  11.5,
                                  weight: FontWeight.w700,
                                  color: c.accent,
                                ),
                              ),
                            ),
                          ],
                        ),
                      ),
                      TagPill(
                        label:
                            '${_nodes.length} NODES · ${_edges.length} EDGES · ${_pulsePool.activeCount} PULSES',
                        tone: TagTone.neutral,
                      ),
                      if (_nodeById['res:gi:scorecard'] case final giNode?
                          when giNode.subtitle.isNotEmpty)
                        TagPill(
                          key: const ValueKey('whole-brain-gi-scorecard-pill'),
                          label: 'GI · ${giNode.subtitle.toUpperCase()}',
                          tone: TagTone.done,
                          icon: LucideIcons.sparkles,
                        ),
                      if (_observatory case final obs?) ...[
                        TagPill(
                          key: const ValueKey('observatory-hud-scorecard'),
                          label:
                              'S1 ${obs.system1OffloadPercent.toStringAsFixed(0)}% · D_B ${obs.fractalDimension.toStringAsFixed(2)} · ${obs.promotedRuleCount} RULES · ${obs.knotCount} KNOTS',
                          tone: obs.promotedRuleCount > 0 || obs.knotCount > 0
                              ? TagTone.done
                              : TagTone.neutral,
                          icon: LucideIcons.sparkles,
                        ),
                        TagPill(
                          key: const ValueKey('observatory-hud-pin-vault'),
                          label:
                              'PIN-VAULT ${obs.pinVaultStatus.toUpperCase()}',
                          tone: switch (obs.pinVaultStatus.toLowerCase()) {
                            'unlocked' => TagTone.done,
                            'locked' => TagTone.working,
                            _ => TagTone.neutral,
                          },
                          icon: LucideIcons.shieldCheck,
                        ),
                        TagPill(
                          key: const ValueKey('observatory-hud-pool'),
                          label: obs.poolRamLimitMb > 0
                              ? 'POOL ${obs.activeCompartments}/${obs.parkedCompartments} · ${obs.poolRamUsedMb.toStringAsFixed(0)}/${obs.poolRamLimitMb.toStringAsFixed(0)}MB'
                              : 'POOL ${obs.activeCompartments}/${obs.parkedCompartments} · ${obs.poolRamUsedMb.toStringAsFixed(0)}MB',
                          tone: obs.activeCompartments > 0
                              ? TagTone.working
                              : TagTone.neutral,
                          icon: LucideIcons.cpu,
                        ),
                        Container(
                          key: const ValueKey('observatory-hud-replicas'),
                          padding: const EdgeInsets.symmetric(
                            horizontal: 8,
                            vertical: 4,
                          ),
                          decoration: BoxDecoration(
                            color: c.accentTint,
                            borderRadius: BorderRadius.circular(tokens.pill),
                            border: Border.all(
                              color: c.accent.withValues(alpha: 0.35),
                            ),
                          ),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              SizedBox(
                                width: 13,
                                height: 13,
                                child: SvgPicture.asset(
                                  'assets/icons/lan_mesh_node.svg',
                                  colorFilter: ColorFilter.mode(
                                    c.accent,
                                    BlendMode.srcIn,
                                  ),
                                ),
                              ),
                              const SizedBox(width: 5),
                              Text(
                                obs.replicaStatus.isNotEmpty
                                    ? '${obs.activeReplica.toUpperCase()} · ${obs.replicaStatus.toUpperCase()}'
                                    : obs.activeReplica.toUpperCase(),
                                style: UiType.tabularStyle(
                                  11.5,
                                  weight: FontWeight.w600,
                                  color: c.accent,
                                ),
                              ),
                            ],
                          ),
                        ),
                      ],
                      if (_highlightedTraceId != null &&
                          _highlightedTraceId!.isNotEmpty)
                        TagPill(
                          label: 'TRACE $_highlightedTraceId',
                          tone: TagTone.done,
                          icon: LucideIcons.gitCommitHorizontal,
                        ),
                    ],
                  ),
                ),
              ),
            if (_effectiveShowTimeline && !widget.compact)
              Positioned(
                left: 16,
                right: inspectorOpen && !narrowInspector ? 404 : 16,
                bottom: inspectorOpen && narrowInspector
                    ? math.min(constraints.maxHeight * 0.52, 360.0) + 24
                    : 14,
                child: _buildTimelineScrubber(c, tokens),
              ),
            if (inspectorOpen)
              Positioned(
                top: narrowInspector ? null : 14,
                left: narrowInspector ? 14 : null,
                right: 14,
                bottom: 14,
                width: narrowInspector ? null : 376,
                height: narrowInspector
                    ? math.min(constraints.maxHeight * 0.52, 360.0)
                    : null,
                child: UiSharedAxisTransition(
                  contentKey: _inspection!.elementId,
                  axis: narrowInspector ? Axis.vertical : Axis.horizontal,
                  child: BrainInspectorDrawer(
                    inspection: _inspection!,
                    isLoading: _inspectionLoading,
                    highlightedTraceId: _highlightedTraceId,
                    onSelectTrace: (trace) {
                      setState(() => _highlightedTraceId = trace);
                    },
                    onClearTrace: () {
                      setState(() => _highlightedTraceId = null);
                    },
                    onClose: () {
                      setState(() {
                        _inspection = null;
                        _selectedId = null;
                        _highlightedTraceId = null;
                        _rotationPausedByUser = false;
                      });
                    },
                  ),
                ),
              ),
          ],
        );
      },
    );

    if (widget.ambientOpacity < 1.0) {
      return Opacity(
        opacity: widget.ambientOpacity.clamp(0.0, 1.0),
        child: body,
      );
    }
    return body;
  }

  Widget _buildTimelineScrubber(UiColors c, UiTokens tokens) {
    return UiAcrylicSurface(
      key: const ValueKey('whole-brain-timeline-scrubber'),
      radius: tokens.card,
      shadows: UiShadows.md(c),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
      child: Row(
        children: [
          InkWell(
            key: const ValueKey('whole-brain-live-badge'),
            borderRadius: BorderRadius.circular(tokens.pill),
            onTap: _jumpToLive,
            child: TagPill(
              label: _isLive
                  ? 'LIVE'
                  : '${_scrubOffsetSec.toStringAsFixed(0)}s',
              tone: _isLive ? TagTone.done : TagTone.working,
              icon: _isLive ? LucideIcons.radio : LucideIcons.history,
            ),
          ),
          const SizedBox(width: 8),
          IconButton(
            key: const ValueKey('whole-brain-play-pause'),
            onPressed: () {
              setState(() {
                _isPlaying = !_isPlaying;
              });
            },
            icon: Icon(
              _isPlaying ? LucideIcons.pause : LucideIcons.play,
              size: 15,
              color: c.textStrong,
            ),
            visualDensity: VisualDensity.compact,
            tooltip: _isPlaying ? 'Pause' : 'Play',
          ),
          Expanded(
            child: SliderTheme(
              data: SliderTheme.of(context).copyWith(
                trackHeight: 3,
                thumbShape: const RoundSliderThumbShape(enabledThumbRadius: 6),
                overlayShape: const RoundSliderOverlayShape(overlayRadius: 12),
                activeTrackColor: c.accent,
                inactiveTrackColor: c.borderHairline,
                thumbColor: _isLive ? c.done : c.working,
              ),
              child: Slider(
                key: const ValueKey('whole-brain-scrubber-slider'),
                min: -60.0,
                max: 0.0,
                value: _scrubOffsetSec.clamp(-60.0, 0.0),
                onChanged: (value) {
                  setState(() {
                    _scrubOffsetSec = value;
                    _isLive = value >= -0.25;
                    if (!_isLive) {
                      _isPlaying = false;
                      _evaluateScrubbedPulses();
                    } else {
                      _jumpToLive();
                    }
                  });
                },
              ),
            ),
          ),
          const SizedBox(width: 8),
          ListenableBuilder(
            listenable: _camera,
            builder: (_, _) => Text(
              '${_camera.zoom.toStringAsFixed(2)}x',
              style: UiType.tabularStyle(12, color: c.textMuted),
            ),
          ),
          const SizedBox(width: 6),
          _ScrubberBtn(
            key: const ValueKey('whole-brain-zoom-out'),
            icon: LucideIcons.zoomOut,
            tooltip: 'Zoom out',
            onTap: () => _camera.zoomBy(0.82),
          ),
          const SizedBox(width: 4),
          _ScrubberBtn(
            key: const ValueKey('whole-brain-zoom-in'),
            icon: LucideIcons.zoomIn,
            tooltip: 'Zoom in',
            onTap: () => _camera.zoomBy(1.22),
          ),
          const SizedBox(width: 4),
          _ScrubberBtn(
            key: const ValueKey('whole-brain-reset-camera'),
            icon: LucideIcons.rotateCcw,
            tooltip: 'Reset camera',
            onTap: () {
              _rotationPausedByUser = false;
              _camera.reset(zoom: widget.initialZoom);
            },
          ),
        ],
      ),
    );
  }
}

class _ScrubberBtn extends StatelessWidget {
  const _ScrubberBtn({
    super.key,
    required this.icon,
    required this.tooltip,
    required this.onTap,
  });

  final IconData icon;
  final String tooltip;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Tooltip(
      message: tooltip,
      child: InkWell(
        borderRadius: const BorderRadius.all(Radius.circular(999)),
        onTap: onTap,
        child: Container(
          width: 26,
          height: 26,
          alignment: Alignment.center,
          decoration: BoxDecoration(
            color: c.surfaceSunk,
            shape: BoxShape.circle,
            border: Border.all(color: c.borderHairline),
          ),
          child: Icon(icon, size: 13, color: c.textMuted),
        ),
      ),
    );
  }
}
