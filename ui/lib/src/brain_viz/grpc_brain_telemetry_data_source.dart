import 'dart:async';
import 'dart:convert';

import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../generated/neurons.pb.dart' as pb;
import 'brain_viz_models.dart';

part 'grpc_brain_telemetry_data_source_http.dart';

typedef BrainContractReader = Future<Map<String, dynamic>?> Function(
  String contract,
  String key,
  String method,
);

class GrpcBrainTelemetryDataSource implements BrainTelemetryDataSource {
  GrpcBrainTelemetryDataSource({
    required this.brainId,
    this.client,
    this.readContract,
    this.watchJournal,
  });

  static const _debuggerContract =
      'IntoChat.OS.Modules.Apps.Debugger.IDebuggerReads';
  static const _debuggerKey = 'creator/reads';

  final String brainId;
  final IntoChatOSUiClient? client;
  final BrainContractReader? readContract;
  final Stream<List<JournalTailSignal>> Function(String brainId, int since)?
  watchJournal;

  int _revision = 0;

  bool get _canUseGrpc =>
      client != null && client!.grpcLive && client!.channel is NeuronChannel;

  NeuronChannel? get _grpcChannel =>
      _canUseGrpc ? client!.channel as NeuronChannel : null;

  @override
  Stream<BrainVizFrame> streamActivity({
    bool includeTier2 = false,
    int replaySeconds = 30,
  }) {
    StreamSubscription<Object?>? innerSub;
    var cancelled = false;
    late StreamController<BrainVizFrame> controller;
    controller = StreamController<BrainVizFrame>(
      onListen: () async {
        final grpc = _grpcChannel;
        if (grpc != null) {
          try {
            final done = Completer<void>();
            innerSub = grpc
                .streamBrainActivity(
                  brainId,
                  includeTier2Constellations: includeTier2,
                  replaySeconds: replaySeconds,
                )
                .listen(
                  (frame) {
                    if (cancelled || controller.isClosed) return;
                    final mapped = _mapFrameProto(frame);
                    if (mapped != null) controller.add(mapped);
                  },
                  onError: (Object e, StackTrace st) {
                    if (!done.isCompleted) done.completeError(e, st);
                  },
                  onDone: () {
                    if (!done.isCompleted) done.complete();
                  },
                  cancelOnError: true,
                );
            await done.future;
            if (!controller.isClosed) await controller.close();
            return;
          } catch (_) {
            innerSub = null;
          }
        }

        if (cancelled) {
          if (!controller.isClosed) await controller.close();
          return;
        }

        await _pipeHttpFallback(
          controller: controller,
          includeTier2: includeTier2,
          isCancelled: () => cancelled,
          setInnerSub: (sub) => innerSub = sub,
        );
      },
      onCancel: () {
        cancelled = true;
        final active = innerSub;
        innerSub = null;
        return active?.cancel();
      },
    );
    return controller.stream;
  }

  @override
  Future<BrainElementInspection> inspectElement({
    required String elementId,
    required String elementKind,
    String traceId = '',
  }) async {
    final grpc = _grpcChannel;
    if (grpc != null) {
      final reply = await grpc.inspectBrainElement(
        brainId,
        elementId: elementId,
        elementKind: elementKind,
        traceId: traceId,
      );
      return _mapInspectionProto(
        reply,
        requestedKind: elementKind,
        requestedTraceId: traceId,
      );
    }

    return _inspectHttpFallback(
      elementId: elementId,
      elementKind: elementKind,
      traceId: traceId,
    );
  }

  BrainVizFrame? _mapFrameProto(pb.BrainActivityFrameProto frame) {
    if (frame.hasSnapshot()) {
      final snap = frame.snapshot;
      final rev = ++_revision;
      final serverMs = snap.serverTimeMs.toInt();
      return BrainVizFrame(
        snapshot: BrainVizSnapshot(
          brainId: brainId,
          revision: rev,
          timestampMs: serverMs,
          nodes: [for (final n in snap.nodes) _mapNodeProto(n)],
          edges: [for (final e in snap.edges) _mapEdgeProto(e)],
          observatory: snap.hasObservatory()
              ? _mapObservatoryProto(snap.observatory)
              : null,
        ),
        serverTimeMs: serverMs,
      );
    }

    if (frame.hasDelta()) {
      final delta = frame.delta;
      final rev = ++_revision;
      final serverMs = delta.serverTimeMs.toInt();
      return BrainVizFrame(
        delta: BrainVizTopologyDelta(
          revision: rev,
          timestampMs: serverMs,
          upsertedNodes: [
            for (final n in delta.upsertedNodes) _mapNodeProto(n),
          ],
          removedNodeIds: List<String>.unmodifiable(delta.removedNodeIds),
          upsertedEdges: [
            for (final e in delta.upsertedEdges) _mapEdgeProto(e),
          ],
          removedEdgeIds: List<String>.unmodifiable(delta.removedEdgeIds),
          observatory: delta.hasObservatory()
              ? _mapObservatoryProto(delta.observatory)
              : null,
        ),
        serverTimeMs: serverMs,
      );
    }

    if (frame.hasFlights()) {
      final batch = frame.flights;
      final serverMs = batch.serverTimeMs.toInt();
      return BrainVizFrame(
        flights: [for (final f in batch.flights) _mapFlightProto(f)],
        serverTimeMs: serverMs,
      );
    }

    return null;
  }

  BrainVizNode _mapNodeProto(pb.BrainNodeProto proto) {
    final kind = BrainVizNodeKind.parse(proto.kind);
    String? appId;
    final id = proto.id;
    if (id.startsWith('lobe:exp:')) {
      appId = id.substring('lobe:exp:'.length);
    } else if (id.contains('/app.')) {
      final after = id.split('/app.').last;
      appId = after.split('/').first;
    } else if (id.contains('/apps/')) {
      final after = id.split('/apps/').last;
      appId = after.split('/').first;
    }
    return BrainVizNode(
      id: id,
      label: proto.label.isNotEmpty ? proto.label : id,
      subtitle: proto.contractOrType,
      lobeId: proto.lobeId.isNotEmpty ? proto.lobeId : 'lobe:ui',
      tier: proto.tier,
      kind: kind,
      neuronUri: id.startsWith('lobe:') || id.startsWith('mem:')
          ? id
          : 'neuron://$id',
      contractOrType: proto.contractOrType,
      weight: proto.weight > 0 ? proto.weight : 1.0,
      active: proto.active,
      appId: appId,
      knotModality: proto.knotModality,
      isStablePattern: proto.isStablePattern,
    );
  }

  BrainVizObservatorySummary _mapObservatoryProto(
    pb.BrainVizObservatorySummaryProto obs,
  ) => BrainVizObservatorySummary(
    system1OffloadPercent: obs.system1OffloadPercent,
    fractalDimension: obs.fractalDimension,
    promotedRuleCount: obs.promotedRuleCount,
    knotCount: obs.knotCount,
    meanGateLatencyMs: obs.meanGateLatencyMs,
    pinVaultStatus: obs.pinVaultStatus.isNotEmpty
        ? obs.pinVaultStatus
        : 'Unavailable',
    activeCompartments: obs.activeCompartments,
    parkedCompartments: obs.parkedCompartments,
    poolRamUsedMb: obs.poolRamUsedMb,
    poolRamLimitMb: obs.poolRamLimitMb,
    replicaStatus: obs.replicaStatus,
    activeReplica: obs.activeReplica.isNotEmpty ? obs.activeReplica : 'os-a',
  );

  BrainVizEdge _mapEdgeProto(pb.BrainEdgeProto proto) {
    final protoWeight = proto.weight;
    final parsedWeight = double.tryParse(proto.label)?.abs();
    final resolvedWeight = protoWeight > 0.0
        ? protoWeight
        : (parsedWeight != null && parsedWeight > 0.0 ? parsedWeight : 1.0);
    return BrainVizEdge(
      id: proto.id,
      fromId: proto.sourceId,
      toId: proto.targetId,
      kind: BrainVizEdgeKind.parse(proto.kind),
      signalAlias: proto.label,
      weight: resolvedWeight,
      tier:
          proto.sourceId.startsWith('mem:') ||
              proto.targetId.startsWith('mem:') ||
              proto.sourceId.startsWith('relate:') ||
              proto.targetId.startsWith('relate:') ||
              proto.sourceId.startsWith('res:') ||
              proto.targetId.startsWith('res:')
          ? 2
          : 1,
    );
  }

  BrainSignalFlight _mapFlightProto(pb.SignalFlightProto proto) {
    final latencyMs = proto.durationUs.toInt() / 1000.0;
    return BrainSignalFlight(
      id: proto.id,
      traceId: proto.traceId,
      fromId: proto.sourceId,
      toId: proto.targetId,
      kind: BrainActivityKind.parse(proto.kind, isError: proto.isError),
      signalName: proto.label,
      timestampMs: proto.timestampMs.toInt(),
      durationMs: 850,
      isError: proto.isError,
      latencyMs: latencyMs,
    );
  }

  BrainElementInspection _mapInspectionProto(
    pb.InspectBrainElementReply reply, {
    required String requestedKind,
    required String requestedTraceId,
  }) {
    final hops = <BrainCausalHop>[
      for (var i = 0; i < reply.causalChain.length; i++)
        BrainCausalHop(
          hopIndex: i,
          traceId: requestedTraceId,
          sourceId: reply.causalChain[i].sourceId,
          targetId: reply.causalChain[i].targetId,
          kind: BrainActivityKind.parse(
            reply.causalChain[i].kind,
            isError: reply.causalChain[i].isError,
          ),
          signalOrMethod: reply.causalChain[i].label,
          timestampMs: reply.causalChain[i].timestampMs.toInt(),
          durationMs: reply.causalChain[i].durationUs.toInt() / 1000.0,
          isError: reply.causalChain[i].isError,
        ),
    ];

    return BrainElementInspection(
      elementId: reply.elementId.isNotEmpty ? reply.elementId : '',
      elementKind: reply.kind.isNotEmpty ? reply.kind : requestedKind,
      title: reply.title.isNotEmpty ? reply.title : reply.elementId,
      neuronUri:
          reply.elementId.startsWith('lobe:') ||
              reply.elementId.startsWith('mem:')
          ? reply.elementId
          : 'neuron://${reply.elementId}',
      traceId: requestedTraceId,
      redactedStateJson: reply.stateJson.isNotEmpty ? reply.stateJson : '{}',
      signalPayloadJson: reply.payloadJson.isNotEmpty
          ? reply.payloadJson
          : '{}',
      csharpSource: reply.csharpSource,
      featureSource: reply.featureSource,
      causalHops: hops,
    );
  }

}
