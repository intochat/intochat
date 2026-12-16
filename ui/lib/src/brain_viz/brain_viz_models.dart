import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/foundation.dart';
import 'package:flutter/painting.dart' show Color;

import '../theme/icons/scene_palette.dart';

enum BrainNodeStatus {
  active,
  working,
  needsYou,
  idle,
  error,
  healthy,
  warning,
}

enum BrainNodeKind { assistant, app, storage, compute, model, workflow }

@immutable
class BrainNode3D {
  const BrainNode3D({
    required this.id,
    required this.label,
    String? uri,
    String? neuronUri,
    this.kind = BrainNodeKind.app,
    required this.position,
    this.status = BrainNodeStatus.idle,
    this.subtitle,
    String? moduleId,
    String? module,
    this.signalsPerMin = 12,
    this.appId,
  }) : uri = uri ?? neuronUri ?? 'neuron://local/$id',
       moduleId = moduleId ?? module ?? 'IntoChat.OS.Core';

  final String id;
  final String label;
  final String uri;
  final BrainNodeKind kind;

  /// Normalized 3D coordinates in [-1.0, 1.0].
  final (double x, double y, double z) position;
  final BrainNodeStatus status;
  final String? subtitle;
  final String moduleId;
  final int signalsPerMin;
  final String? appId;

  String get neuronUri => uri;
  String get module => moduleId;
}

@immutable
class BrainSynapse3D {
  const BrainSynapse3D({
    required this.fromId,
    required this.toId,
    this.signalLabel,
    this.active = false,
    this.trailStep,
  });

  static const int maxTrailSteps = 10;
  static const Color goldTrailColor = BrainScenePalette.goldTrail;

  static double goldTrailOpacity(int step) => step < 0 || step >= maxTrailSteps
      ? 0.0
      : (1.0 - step * 0.10).clamp(0.0, 1.0);

  final String fromId;
  final String toId;
  final String? signalLabel;
  final bool active;
  final int? trailStep;

  String get signalType => signalLabel ?? 'Signal';
}

/// A Fibonacci-sphere point for the [index]th of [count] nodes, normalized to [-1, 1].
(double, double, double) fibonacciSpherePoint(int index, int count) {
  if (count <= 0) return (0.0, 0.0, 0.0);
  final y = 1 - (2 * index + 1) / count;
  final ring = math.sqrt(1 - y * y);
  final theta = math.pi * (3 - math.sqrt(5)) * index;
  const r = 0.78;
  return (r * ring * math.cos(theta), r * y, r * ring * math.sin(theta));
}

/// The live brain of a desktop or an app: a core node and one node per [members] entry
/// on a Fibonacci sphere, each wired to the core.
({List<BrainNode3D> nodes, List<BrainSynapse3D> synapses}) liveBrainTopology({
  required BrainNode3D core,
  required List<BrainNode3D> members,
  Set<String> active = const {},
  Set<String> working = const {},
}) {
  final nodes = <BrainNode3D>[core];
  final synapses = <BrainSynapse3D>[];
  for (var i = 0; i < members.length; i++) {
    final m = members[i];
    final isWorking = working.contains(m.id);
    final isActive = isWorking || active.contains(m.id);
    nodes.add(
      BrainNode3D(
        id: m.id,
        label: m.label,
        uri: m.uri,
        kind: m.kind,
        position: fibonacciSpherePoint(i, members.length),
        status: isWorking
            ? BrainNodeStatus.working
            : isActive
            ? BrainNodeStatus.active
            : m.status,
        subtitle: m.subtitle,
        moduleId: m.moduleId,
        signalsPerMin: m.signalsPerMin,
        appId: m.appId,
      ),
    );
    synapses.add(
      BrainSynapse3D(
        fromId: core.id,
        toId: m.id,
        signalLabel: m.subtitle,
        active: isActive,
        trailStep: isWorking ? 0 : null,
      ),
    );
  }
  return (nodes: nodes, synapses: synapses);
}

/// Semantic zoom LOD tiers for the Whole-Brain Observatory.
enum BrainSemanticZoomTier {
  /// 0.35x - 0.9x: Cortical Experience Lobes + inter-lobe trunk bundles & comets.
  macro,

  /// 0.9x - 2.4x: Individual Aggregate Twins, Screens, and Behavior Scripts + edge labels.
  meso,

  /// 2.4x - 6.0x: Tier 2 Memory (`OwnerRules`, `Facts`, `Episodes`) & RelateDB constellations.
  micro;

  static BrainSemanticZoomTier fromZoom(double zoom) {
    if (zoom < 0.9) return BrainSemanticZoomTier.macro;
    if (zoom < 2.4) return BrainSemanticZoomTier.meso;
    return BrainSemanticZoomTier.micro;
  }

  String get label => switch (this) {
    BrainSemanticZoomTier.macro => 'Macro · Lobes',
    BrainSemanticZoomTier.meso => 'Meso · Twins & Scripts',
    BrainSemanticZoomTier.micro => 'Micro · Memory & RelateDB',
  };
}

/// Topological tier of a node in the Whole-Brain hierarchy.
enum BrainVizTier {
  /// Tier 0: Cortical Experience Lobes on the golden-angle 3D ellipsoid.
  lobe,

  /// Tier 1: Live Aggregate Twins, Screens, and Behavior Scripts.
  twinOrScript,

  /// Tier 2: Memory (`OwnerRules`, `Facts`, `Episodes`) & RelateDB nodes.
  memoryOrGraph;

  static BrainVizTier fromInt(int tier) => switch (tier) {
    <= 0 => BrainVizTier.lobe,
    1 => BrainVizTier.twinOrScript,
    _ => BrainVizTier.memoryOrGraph,
  };
}

/// Architectural kind of a rendered brain element.
enum BrainVizNodeKind {
  lobe,
  twin,
  screen,
  script,
  memoryRule,
  memoryFact,
  memoryEpisode,
  relateNode,
  unknown;

  static BrainVizNodeKind parse(String raw) =>
      switch (raw.trim().toLowerCase()) {
        'lobe' || 'experience_lobe' => BrainVizNodeKind.lobe,
        'twin' || 'aggregate' || 'aggregate_twin' => BrainVizNodeKind.twin,
        'screen' || 'app' => BrainVizNodeKind.screen,
        'script' || 'behavior' || 'behavior_script' => BrainVizNodeKind.script,
        'memory_rule' ||
        'owner_rule' ||
        'rule' ||
        'resonance_rule' ||
        'resonance_abstraction' => BrainVizNodeKind.memoryRule,
        'memory_fact' ||
        'fact' ||
        'memory' ||
        'resonance_concept' => BrainVizNodeKind.memoryFact,
        'memory_episode' || 'episode' => BrainVizNodeKind.memoryEpisode,
        'relate_node' || 'relatedb' || 'relate' => BrainVizNodeKind.relateNode,
        _ => BrainVizNodeKind.unknown,
      };
}

/// Structural synapse edge kind.
enum BrainVizEdgeKind {
  signal,
  invoke,
  memoryRead,
  memoryWrite,
  relation,
  confirmation,
  inhibits;

  static BrainVizEdgeKind parse(String raw) => switch (raw
      .trim()
      .toLowerCase()) {
    'invoke' || 'call' || 'neuron_invoke' => BrainVizEdgeKind.invoke,
    'memory_read' || 'read' => BrainVizEdgeKind.memoryRead,
    'memory_write' || 'write' => BrainVizEdgeKind.memoryWrite,
    'inhibits' || 'inhibit' => BrainVizEdgeKind.inhibits,
    'relation' || 'relate' || 'edge' || 'hebbian' => BrainVizEdgeKind.relation,
    'confirmation' ||
    'gate' ||
    'confirmation_gate' => BrainVizEdgeKind.confirmation,
    _ => BrainVizEdgeKind.signal,
  };
}

/// Activity kind for live and replayed 3D Bezier comet pulses.
enum BrainActivityKind {
  signalPublished,
  signalDelivered,
  neuronInvoke,
  memoryRead,
  memoryWrite,
  confirmationGate,
  fault;

  static BrainActivityKind parse(String raw, {bool isError = false}) {
    if (isError) return BrainActivityKind.fault;
    return switch (raw.trim().toLowerCase()) {
      'signaldelivered' ||
      'signal_delivered' => BrainActivityKind.signalDelivered,
      'neuroninvoke' ||
      'neuron_invoke' ||
      'invoke' => BrainActivityKind.neuronInvoke,
      'memoryread' || 'memory_read' => BrainActivityKind.memoryRead,
      'memorywrite' || 'memory_write' => BrainActivityKind.memoryWrite,
      'confirmationgate' ||
      'confirmation_gate' ||
      'gate' => BrainActivityKind.confirmationGate,
      'fault' || 'error' => BrainActivityKind.fault,
      _ => BrainActivityKind.signalPublished,
    };
  }

  String get label => switch (this) {
    BrainActivityKind.signalPublished => 'SignalPublished',
    BrainActivityKind.signalDelivered => 'SignalDelivered',
    BrainActivityKind.neuronInvoke => 'NeuronInvoke',
    BrainActivityKind.memoryRead => 'MemoryRead',
    BrainActivityKind.memoryWrite => 'MemoryWrite',
    BrainActivityKind.confirmationGate => 'ConfirmationGate',
    BrainActivityKind.fault => 'Fault',
  };
}

/// Wire model for a node in the Whole-Brain Observatory.
@immutable
class BrainVizNode {
  const BrainVizNode({
    required this.id,
    required this.label,
    this.subtitle = '',
    this.lobeId = 'lobe:core',
    this.tier = 1,
    this.kind = BrainVizNodeKind.twin,
    this.neuronUri = '',
    String? contract,
    String? contractOrType,
    this.key = '',
    String? status,
    this.weight = 1.0,
    this.active = false,
    this.signalsPerMin = 0.0,
    this.isError = false,
    this.appId,
    this.initialPosition,
    this.metadata = const {},
    this.knotModality = '',
    this.isStablePattern = false,
  }) : contract = contract ?? contractOrType ?? '',
       status = status ?? (active ? 'active' : 'idle');

  final String id;
  final String label;
  final String subtitle;
  final String lobeId;
  final int tier;
  final BrainVizNodeKind kind;
  final String neuronUri;
  final String contract;
  final String key;
  final String status;
  final double weight;
  final bool active;
  final double signalsPerMin;
  final bool isError;
  final String? appId;
  final (double x, double y, double z)? initialPosition;
  final Map<String, String> metadata;
  final String knotModality;
  final bool isStablePattern;

  String get contractOrType => contract;
  BrainVizTier get tierKind => BrainVizTier.fromInt(tier);

  BrainVizNode copyWith({
    String? id,
    String? label,
    String? subtitle,
    String? lobeId,
    int? tier,
    BrainVizNodeKind? kind,
    String? neuronUri,
    String? contract,
    String? key,
    String? status,
    double? weight,
    bool? active,
    double? signalsPerMin,
    bool? isError,
    String? appId,
    (double x, double y, double z)? initialPosition,
    Map<String, String>? metadata,
    String? knotModality,
    bool? isStablePattern,
  }) => BrainVizNode(
    id: id ?? this.id,
    label: label ?? this.label,
    subtitle: subtitle ?? this.subtitle,
    lobeId: lobeId ?? this.lobeId,
    tier: tier ?? this.tier,
    kind: kind ?? this.kind,
    neuronUri: neuronUri ?? this.neuronUri,
    contract: contract ?? this.contract,
    key: key ?? this.key,
    status: status ?? this.status,
    weight: weight ?? this.weight,
    active: active ?? this.active,
    signalsPerMin: signalsPerMin ?? this.signalsPerMin,
    isError: isError ?? this.isError,
    appId: appId ?? this.appId,
    initialPosition: initialPosition ?? this.initialPosition,
    metadata: metadata ?? this.metadata,
    knotModality: knotModality ?? this.knotModality,
    isStablePattern: isStablePattern ?? this.isStablePattern,
  );
}

/// Wire model for a directed synapse edge between two [BrainVizNode]s.
@immutable
class BrainVizEdge {
  const BrainVizEdge({
    required this.id,
    required this.fromId,
    required this.toId,
    this.kind = BrainVizEdgeKind.signal,
    this.signalAlias = '',
    this.tier = 1,
    this.weight = 1.0,
    this.active = false,
  });

  final String id;
  final String fromId;
  final String toId;
  final BrainVizEdgeKind kind;
  final String signalAlias;
  final int tier;
  final double weight;
  final bool active;
}

/// Sovereign OS cognitive & runtime telemetry summary streamed on snapshot/delta frames.
@immutable
class BrainVizObservatorySummary {
  const BrainVizObservatorySummary({
    this.system1OffloadPercent = 0.0,
    this.fractalDimension = 0.0,
    this.promotedRuleCount = 0,
    this.knotCount = 0,
    this.meanGateLatencyMs = 0.0,
    this.pinVaultStatus = 'Unavailable',
    this.activeCompartments = 0,
    this.parkedCompartments = 0,
    this.poolRamUsedMb = 0.0,
    this.poolRamLimitMb = 0.0,
    this.replicaStatus = '',
    this.activeReplica = 'os-a',
  });

  final double system1OffloadPercent;
  final double fractalDimension;
  final int promotedRuleCount;
  final int knotCount;
  final double meanGateLatencyMs;
  final String pinVaultStatus;
  final int activeCompartments;
  final int parkedCompartments;
  final double poolRamUsedMb;
  final double poolRamLimitMb;
  final String replicaStatus;
  final String activeReplica;
}

/// Initial or full topological snapshot of the Whole-Brain graph.
@immutable
class BrainVizSnapshot {
  const BrainVizSnapshot({
    this.brainId = 'local',
    this.revision = 0,
    this.timestampMs = 0,
    this.nodes = const [],
    this.edges = const [],
    this.recentFlights = const [],
    this.observatory,
  });

  final String brainId;
  final int revision;
  final int timestampMs;
  final List<BrainVizNode> nodes;
  final List<BrainVizEdge> edges;
  final List<BrainSignalFlight> recentFlights;
  final BrainVizObservatorySummary? observatory;

  /// Adapts legacy [BrainNode3D] / [BrainSynapse3D] topology into a
  /// [BrainVizSnapshot] so compact popovers and desktop views share one engine.
  factory BrainVizSnapshot.fromLegacyTopology({
    String brainId = 'local',
    required List<BrainNode3D> nodes,
    required List<BrainSynapse3D> synapses,
  }) {
    final vizNodes = <BrainVizNode>[
      for (final n in nodes)
        BrainVizNode(
          id: n.id,
          label: n.label,
          subtitle: n.subtitle ?? '',
          lobeId: n.kind == BrainNodeKind.assistant
              ? n.id
              : 'lobe:${n.moduleId.toLowerCase()}',
          tier: n.kind == BrainNodeKind.assistant ? 0 : 1,
          kind: switch (n.kind) {
            BrainNodeKind.assistant => BrainVizNodeKind.lobe,
            BrainNodeKind.app => BrainVizNodeKind.screen,
            BrainNodeKind.storage => BrainVizNodeKind.memoryFact,
            BrainNodeKind.compute => BrainVizNodeKind.twin,
            BrainNodeKind.model => BrainVizNodeKind.twin,
            BrainNodeKind.workflow => BrainVizNodeKind.script,
          },
          neuronUri: n.uri,
          status: n.status.name,
          signalsPerMin: n.signalsPerMin.toDouble(),
          isError: n.status == BrainNodeStatus.error,
          appId: n.appId,
          initialPosition: n.position == (0.0, 0.0, 0.0) ? null : n.position,
        ),
    ];
    final vizEdges = <BrainVizEdge>[
      for (var i = 0; i < synapses.length; i++)
        BrainVizEdge(
          id: 'edge:${synapses[i].fromId}->${synapses[i].toId}:$i',
          fromId: synapses[i].fromId,
          toId: synapses[i].toId,
          kind: BrainVizEdgeKind.signal,
          signalAlias: synapses[i].signalLabel ?? '',
          tier: 1,
          active: synapses[i].active,
        ),
    ];
    return BrainVizSnapshot(
      brainId: brainId,
      revision: 1,
      timestampMs: DateTime.now().millisecondsSinceEpoch,
      nodes: vizNodes,
      edges: vizEdges,
    );
  }
}

/// Incremental graph topology delta pushed over the activity stream.
@immutable
class BrainVizTopologyDelta {
  const BrainVizTopologyDelta({
    this.revision = 0,
    this.timestampMs = 0,
    this.addedNodes = const [],
    List<BrainVizNode>? updatedNodes,
    List<BrainVizNode>? upsertedNodes,
    this.removedNodeIds = const [],
    List<BrainVizEdge>? addedEdges,
    List<BrainVizEdge>? upsertedEdges,
    this.removedEdgeIds = const [],
    this.observatory,
  }) : updatedNodes = updatedNodes ?? upsertedNodes ?? const [],
       addedEdges = addedEdges ?? upsertedEdges ?? const [];

  final int revision;
  final int timestampMs;
  final List<BrainVizNode> addedNodes;
  final List<BrainVizNode> updatedNodes;
  final List<String> removedNodeIds;
  final List<BrainVizEdge> addedEdges;
  final List<String> removedEdgeIds;
  final BrainVizObservatorySummary? observatory;

  List<BrainVizNode> get upsertedNodes => updatedNodes;
  List<BrainVizEdge> get upsertedEdges => addedEdges;
}

/// A live or replayed signal flight comet travelling along a 3D arc.
@immutable
class BrainSignalFlight {
  const BrainSignalFlight({
    required this.id,
    required this.traceId,
    required this.fromId,
    required this.toId,
    this.edgeId,
    this.kind = BrainActivityKind.signalPublished,
    this.signalName = '',
    required this.timestampMs,
    this.durationMs = 850,
    this.isError = false,
    this.payloadPreview = '',
    this.latencyMs = 0.0,
  });

  final String id;
  final String traceId;
  final String fromId;
  final String toId;
  final String? edgeId;
  final BrainActivityKind kind;
  final String signalName;
  final int timestampMs;
  final int durationMs;
  final bool isError;
  final String payloadPreview;
  final double latencyMs;
}

/// Stream frame emitted by [BrainTelemetryDataSource.streamActivity].
@immutable
class BrainVizFrame {
  const BrainVizFrame({
    this.snapshot,
    this.delta,
    this.flights = const [],
    this.serverTimeMs = 0,
  });

  final BrainVizSnapshot? snapshot;
  final BrainVizTopologyDelta? delta;
  final List<BrainSignalFlight> flights;
  final int serverTimeMs;
}

/// One hop in a causal execution trace waterfall.
@immutable
class BrainCausalHop {
  const BrainCausalHop({
    required this.hopIndex,
    required this.traceId,
    required this.sourceId,
    required this.targetId,
    this.kind = BrainActivityKind.signalPublished,
    this.signalOrMethod = '',
    this.timestampMs = 0,
    this.durationMs = 0.0,
    this.isError = false,
    this.errorMessage,
    this.payloadJson,
  });

  final int hopIndex;
  final String traceId;
  final String sourceId;
  final String targetId;
  final BrainActivityKind kind;
  final String signalOrMethod;
  final int timestampMs;
  final double durationMs;
  final bool isError;
  final String? errorMessage;
  final String? payloadJson;
}

/// Full drill-down inspection payload returned by
/// [BrainTelemetryDataSource.inspectElement].
@immutable
class BrainElementInspection {
  const BrainElementInspection({
    required this.elementId,
    required this.elementKind,
    required this.title,
    this.neuronUri = '',
    this.lobeId = '',
    this.traceId = '',
    this.redactedStateJson = '{}',
    this.signalPayloadJson = '{}',
    this.causalHops = const [],
    this.sourceLanguage = 'csharp',
    this.sourceFilePath = '',
    this.sourceCode = '',
    this.csharpSource = '',
    this.featureSource = '',
  });

  final String elementId;
  final String elementKind;
  final String title;
  final String neuronUri;
  final String lobeId;
  final String traceId;
  final String redactedStateJson;
  final String signalPayloadJson;
  final List<BrainCausalHop> causalHops;
  final String sourceLanguage;
  final String sourceFilePath;
  final String sourceCode;
  final String csharpSource;
  final String featureSource;

  String get effectiveSourceCode {
    if (sourceCode.trim().isNotEmpty) return sourceCode;
    if (csharpSource.trim().isNotEmpty && featureSource.trim().isNotEmpty) {
      return '// --- .feature ---\n$featureSource\n\n// --- .cs ---\n$csharpSource';
    }
    if (csharpSource.trim().isNotEmpty) return csharpSource;
    return featureSource;
  }

  String get effectiveSourceLanguage {
    if (sourceCode.trim().isNotEmpty) return sourceLanguage;
    if (csharpSource.trim().isNotEmpty) return 'csharp';
    if (featureSource.trim().isNotEmpty) return 'gherkin';
    return sourceLanguage;
  }
}

/// Abstract telemetry & inspection contract consumed by `WholeBrainScene`.
///
/// The desktop host adapts the generated `NeuronsClient` gRPC stream and RPCs
/// into this interface; tests and offline previews can supply deterministic
/// in-memory implementations directly.
abstract class BrainTelemetryDataSource {
  Stream<BrainVizFrame> streamActivity({
    bool includeTier2 = false,
    int replaySeconds = 30,
  });

  Future<BrainElementInspection> inspectElement({
    required String elementId,
    required String elementKind,
    String traceId = '',
  });
}

/// Deterministic controller-backed [BrainTelemetryDataSource] for widget tests,
/// offline previews, and headless verification.
class InMemoryBrainTelemetryDataSource implements BrainTelemetryDataSource {
  InMemoryBrainTelemetryDataSource({
    BrainVizSnapshot? initialSnapshot,
    Future<BrainElementInspection> Function({
      required String elementId,
      required String elementKind,
      String traceId,
    })?
    onInspect,
  }) : _latestSnapshot = initialSnapshot,
       _inspectCallback = onInspect;

  final _controller = StreamController<BrainVizFrame>.broadcast();
  final Future<BrainElementInspection> Function({
    required String elementId,
    required String elementKind,
    String traceId,
  })?
  _inspectCallback;

  BrainVizSnapshot? _latestSnapshot;
  final List<BrainSignalFlight> _flightBuffer = [];
  bool _lastIncludeTier2 = false;
  bool _disposed = false;

  bool get lastIncludeTier2 => _lastIncludeTier2;

  void emitSnapshot(BrainVizSnapshot snapshot) {
    if (_disposed) return;
    _latestSnapshot = snapshot;
    for (final f in snapshot.recentFlights) {
      _recordFlight(f);
    }
    _controller.add(
      BrainVizFrame(snapshot: snapshot, serverTimeMs: snapshot.timestampMs),
    );
  }

  void emitDelta(BrainVizTopologyDelta delta) {
    if (_disposed) return;
    _controller.add(
      BrainVizFrame(delta: delta, serverTimeMs: delta.timestampMs),
    );
  }

  void emitFlights(List<BrainSignalFlight> flights, {int? serverTimeMs}) {
    if (_disposed) return;
    for (final f in flights) {
      _recordFlight(f);
    }
    _controller.add(
      BrainVizFrame(
        flights: flights,
        serverTimeMs: serverTimeMs ?? DateTime.now().millisecondsSinceEpoch,
      ),
    );
  }

  void _recordFlight(BrainSignalFlight f) {
    _flightBuffer.add(f);
    if (_flightBuffer.length > 4096) {
      _flightBuffer.removeRange(0, _flightBuffer.length - 4096);
    }
  }

  @override
  Stream<BrainVizFrame> streamActivity({
    bool includeTier2 = false,
    int replaySeconds = 30,
  }) async* {
    _lastIncludeTier2 = includeTier2;
    final snap = _latestSnapshot;
    if (snap != null) {
      final filteredNodes = includeTier2
          ? snap.nodes
          : snap.nodes.where((n) => n.tier < 2).toList(growable: false);
      final visibleIds = {for (final n in filteredNodes) n.id};
      final filteredEdges = snap.edges
          .where(
            (e) => visibleIds.contains(e.fromId) && visibleIds.contains(e.toId),
          )
          .toList(growable: false);
      final cutoff =
          DateTime.now().millisecondsSinceEpoch - replaySeconds * 1000;
      final replay = _flightBuffer
          .where((f) => f.timestampMs >= cutoff)
          .toList(growable: false);
      yield BrainVizFrame(
        snapshot: BrainVizSnapshot(
          brainId: snap.brainId,
          revision: snap.revision,
          timestampMs: snap.timestampMs,
          nodes: filteredNodes,
          edges: filteredEdges,
          recentFlights: replay,
          observatory: snap.observatory,
        ),
        serverTimeMs: DateTime.now().millisecondsSinceEpoch,
      );
    }
    yield* _controller.stream;
  }

  @override
  Future<BrainElementInspection> inspectElement({
    required String elementId,
    required String elementKind,
    String traceId = '',
  }) async {
    if (_inspectCallback != null) {
      return _inspectCallback(
        elementId: elementId,
        elementKind: elementKind,
        traceId: traceId,
      );
    }
    BrainVizNode? node;
    final snap = _latestSnapshot;
    if (snap != null) {
      for (final n in snap.nodes) {
        if (n.id == elementId) {
          node = n;
          break;
        }
      }
    }
    final matchingFlights = _flightBuffer
        .where(
          (f) =>
              (traceId.isNotEmpty && f.traceId == traceId) ||
              f.fromId == elementId ||
              f.toId == elementId ||
              f.edgeId == elementId ||
              f.id == elementId,
        )
        .take(24)
        .toList(growable: false);

    return BrainElementInspection(
      elementId: elementId,
      elementKind: elementKind,
      title: node?.label ?? elementId,
      neuronUri: node?.neuronUri ?? '',
      lobeId: node?.lobeId ?? '',
      traceId: traceId.isNotEmpty
          ? traceId
          : (matchingFlights.isNotEmpty ? matchingFlights.first.traceId : ''),
      redactedStateJson:
          '{\n  "id": "$elementId",\n  "kind": "$elementKind",\n  "status": "${node?.status ?? 'active'}"\n}',
      signalPayloadJson:
          matchingFlights.isNotEmpty &&
              matchingFlights.last.payloadPreview.isNotEmpty
          ? matchingFlights.last.payloadPreview
          : '{}',
      causalHops: [
        for (var i = 0; i < matchingFlights.length; i++)
          BrainCausalHop(
            hopIndex: i,
            traceId: matchingFlights[i].traceId,
            sourceId: matchingFlights[i].fromId,
            targetId: matchingFlights[i].toId,
            kind: matchingFlights[i].kind,
            signalOrMethod: matchingFlights[i].signalName,
            timestampMs: matchingFlights[i].timestampMs,
            durationMs: matchingFlights[i].latencyMs > 0
                ? matchingFlights[i].latencyMs
                : matchingFlights[i].durationMs.toDouble(),
            isError: matchingFlights[i].isError,
            payloadJson: matchingFlights[i].payloadPreview,
          ),
      ],
    );
  }

  void dispose() {
    _disposed = true;
    unawaited(_controller.close());
  }
}
