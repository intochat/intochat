import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/foundation.dart';
import 'package:flutter/painting.dart' show Color;

import '../theme/icons/scene_palette.dart';

part 'brain_viz_models_topology.dart';
part 'brain_viz_models_telemetry.dart';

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

(double, double, double) fibonacciSpherePoint(int index, int count) {
  if (count <= 0) return (0.0, 0.0, 0.0);
  final y = 1 - (2 * index + 1) / count;
  final ring = math.sqrt(1 - y * y);
  final theta = math.pi * (3 - math.sqrt(5)) * index;
  const r = 0.78;
  return (r * ring * math.cos(theta), r * y, r * ring * math.sin(theta));
}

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

enum BrainSemanticZoomTier {
  macro,

  meso,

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

enum BrainVizTier {
  lobe,

  twinOrScript,

  memoryOrGraph;

  static BrainVizTier fromInt(int tier) => switch (tier) {
    <= 0 => BrainVizTier.lobe,
    1 => BrainVizTier.twinOrScript,
    _ => BrainVizTier.memoryOrGraph,
  };
}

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

