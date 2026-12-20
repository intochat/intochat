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

part 'whole_brain_scene_stream.dart';
part 'whole_brain_scene_interaction.dart';
part 'whole_brain_scene_build.dart';
part 'whole_brain_scene_timeline.dart';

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

  bool _isLive = true;
  bool _isPlaying = true;
  double _scrubOffsetSec = 0.0;
  double _latestServerMs = 0.0;
  double _lastReplayEvalMs = -1.0;

  String? _selectedId;
  String? _hoveredId;
  String? _highlightedTraceId;
  BrainElementInspection? _inspection;
  bool _inspectionLoading = false;
  int _inspectSeq = 0;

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


  void _rebuild(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) => _buildScene(context);
}
