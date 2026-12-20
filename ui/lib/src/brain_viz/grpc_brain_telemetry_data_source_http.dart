part of 'grpc_brain_telemetry_data_source.dart';

extension _GrpcBrainTelemetryHttpFallback on GrpcBrainTelemetryDataSource {
  Future<Map<String, dynamic>?> _callContract(
    String contract,
    String key,
    String method,
  ) {
    if (readContract != null) {
      return readContract!(contract, key, method);
    }
    final uiClient = client;
    if (uiClient != null) {
      final scopedKey = key.startsWith('$brainId/') ? key : '$brainId/$key';
      return uiClient.channel.call(
        brainId,
        contract,
        scopedKey,
        method,
        const [],
      );
    }
    return Future.value(null);
  }

  Future<void> _pipeHttpFallback({
    required StreamController<BrainVizFrame> controller,
    required bool includeTier2,
    required bool Function() isCancelled,
    required void Function(StreamSubscription<Object?>?) setInnerSub,
  }) async {
    Map<String, dynamic>? topologyJson;
    try {
      topologyJson = await _callContract(
        GrpcBrainTelemetryDataSource._debuggerContract,
        GrpcBrainTelemetryDataSource._debuggerKey,
        'Topology',
      );
    } catch (_) {
      topologyJson = null;
    }

    if (isCancelled() || controller.isClosed) {
      if (!controller.isClosed) await controller.close();
      return;
    }

    final snapshot = _parseHttpTopology(
      topologyJson,
      includeTier2: includeTier2,
    );
    if (snapshot != null && !controller.isClosed) {
      controller.add(
        BrainVizFrame(snapshot: snapshot, serverTimeMs: snapshot.timestampMs),
      );
    }

    final tailFn =
        watchJournal ??
        (client == null
            ? null
            : (String b, int since) => client!.watchJournal(b, since: since));
    if (tailFn == null || isCancelled()) {
      if (!controller.isClosed) await controller.close();
      return;
    }

    var since = 0;
    try {
      final headResp = await _callContract(
        GrpcBrainTelemetryDataSource._debuggerContract,
        GrpcBrainTelemetryDataSource._debuggerKey,
        'Head',
      );
      final rawHead = headResp?['value'];
      if (rawHead is num) {
        since = rawHead.toInt();
      }
    } catch (_) {
      if (!controller.isClosed) await controller.close();
      return;
    }

    if (isCancelled() || controller.isClosed) {
      if (!controller.isClosed) await controller.close();
      return;
    }

    final knownEdges = snapshot?.edges ?? const <BrainVizEdge>[];
    final done = Completer<void>();
    final sub = tailFn(brainId, since).listen(
      (signals) {
        if (isCancelled() || controller.isClosed || signals.isEmpty) return;
        final nowMs = DateTime.now().millisecondsSinceEpoch;
        final flights = <BrainSignalFlight>[];
        for (final sig in signals) {
          final targets = knownEdges
              .where((e) => e.signalAlias == sig.alias)
              .map((e) => e.toId)
              .toList(growable: false);
          if (targets.isEmpty) {
            flights.add(
              BrainSignalFlight(
                id: 'tail:${sig.seq}',
                traceId: sig.traceId ?? '',
                fromId: sig.publisher,
                toId: 'lobe:chat',
                signalName: sig.alias,
                timestampMs: nowMs,
              ),
            );
          } else {
            for (final target in targets) {
              flights.add(
                BrainSignalFlight(
                  id: 'tail:${sig.seq}:$target',
                  traceId: sig.traceId ?? '',
                  fromId: sig.publisher.isEmpty ? 'lobe:chat' : sig.publisher,
                  toId: target,
                  signalName: sig.alias,
                  timestampMs: nowMs,
                ),
              );
            }
          }
        }
        if (flights.isNotEmpty && !controller.isClosed) {
          controller.add(BrainVizFrame(flights: flights, serverTimeMs: nowMs));
        }
      },
      onError: (Object e, StackTrace st) {
        if (!isCancelled() && !controller.isClosed) {
          controller.addError(e, st);
        }
        if (!done.isCompleted) done.complete();
      },
      onDone: () {
        if (!done.isCompleted) done.complete();
      },
    );
    setInnerSub(sub);
    await done.future;
    setInnerSub(null);
    if (!controller.isClosed) await controller.close();
  }

  BrainVizSnapshot? _parseHttpTopology(
    Map<String, dynamic>? json, {
    required bool includeTier2,
  }) {
    if (json == null) return null;
    final rawNodes = json['nodes'];
    final rawEdges = json['edges'];
    if (rawNodes is! List) return null;

    final nodes = <BrainVizNode>[
      const BrainVizNode(
        id: 'lobe:chat',
        label: 'Chat & Conversations',
        lobeId: 'lobe:chat',
        tier: 0,
        kind: BrainVizNodeKind.lobe,
        weight: 1.5,
      ),
      const BrainVizNode(
        id: 'lobe:memory',
        label: 'Memory',
        lobeId: 'lobe:memory',
        tier: 0,
        kind: BrainVizNodeKind.lobe,
        weight: 1.5,
      ),
      const BrainVizNode(
        id: 'lobe:ui',
        label: 'UI & Shell',
        lobeId: 'lobe:ui',
        tier: 0,
        kind: BrainVizNodeKind.lobe,
        weight: 1.5,
      ),
    ];

    for (final item in rawNodes) {
      if (item is! Map) continue;
      final id = '${item['id'] ?? ''}'.trim();
      if (id.isEmpty) continue;
      final label = '${item['label'] ?? id}';
      final role = '${item['role'] ?? 'twin'}';
      final tier = id.startsWith('mem:') || id.startsWith('relate:') ? 2 : 1;
      if (!includeTier2 && tier >= 2) continue;
      final lobe = id.contains('memory') || id.startsWith('mem:')
          ? 'lobe:memory'
          : (id.contains('ino') || id.contains('chat')
                ? 'lobe:chat'
                : 'lobe:ui');
      nodes.add(
        BrainVizNode(
          id: id,
          label: label,
          subtitle: role,
          lobeId: lobe,
          tier: tier,
          kind: BrainVizNodeKind.parse(role),
          neuronUri: 'neuron://$id',
          contractOrType: role,
        ),
      );
    }

    final visibleIds = {for (final n in nodes) n.id};
    final edges = <BrainVizEdge>[];
    if (rawEdges is List) {
      for (var i = 0; i < rawEdges.length; i++) {
        final item = rawEdges[i];
        if (item is! Map) continue;
        final rawFrom = '${item['from'] ?? ''}'.trim();
        final to = '${item['to'] ?? ''}'.trim();
        final signal = '${item['signal'] ?? ''}';
        final kind = '${item['kind'] ?? 'signal'}';
        final from = rawFrom.isEmpty || rawFrom == '*' ? 'lobe:ui' : rawFrom;
        if (!visibleIds.contains(from) || !visibleIds.contains(to)) continue;
        edges.add(
          BrainVizEdge(
            id: 'http:$from->$to:$signal:$i',
            fromId: from,
            toId: to,
            kind: BrainVizEdgeKind.parse(kind),
            signalAlias: signal,
          ),
        );
      }
    }

    final nowMs = DateTime.now().millisecondsSinceEpoch;
    return BrainVizSnapshot(
      brainId: brainId,
      revision: ++_revision,
      timestampMs: nowMs,
      nodes: nodes,
      edges: edges,
    );
  }

  Future<BrainElementInspection> _inspectHttpFallback({
    required String elementId,
    required String elementKind,
    required String traceId,
  }) async {
    String stateJson = '{}';
    final uiClient = client;
    if (uiClient != null && elementId.contains('/')) {
      final parts = elementId.split('/');
      if (parts.length >= 3) {
        try {
          final state = await uiClient.channel.readState(
            brainId,
            parts[1],
            '${parts[0]}/${parts.sublist(2).join('/')}',
          );
          if (state != null) {
            stateJson = const JsonEncoder.withIndent('  ').convert(state);
          }
        } catch (_) {}
      }
    }
    return BrainElementInspection(
      elementId: elementId,
      elementKind: elementKind,
      title: elementId,
      neuronUri: 'neuron://$elementId',
      traceId: traceId,
      redactedStateJson: stateJson,
    );
  }
}
