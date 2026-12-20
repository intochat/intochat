part of 'brain_viz_models.dart';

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

