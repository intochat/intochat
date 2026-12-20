part of 'brain_viz_models.dart';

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
