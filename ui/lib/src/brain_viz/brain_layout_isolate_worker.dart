part of 'brain_layout_isolate.dart';

final class _IsolateTopologyMsg {
  const _IsolateTopologyMsg({
    required this.revision,
    required this.nodeCount,
    required this.tiers,
    required this.lobeOwner,
    required this.edgeFrom,
    required this.edgeTo,
    required this.positions,
  });

  final int revision;
  final int nodeCount;
  final Int32List tiers;
  final Int32List lobeOwner;
  final Int32List edgeFrom;
  final Int32List edgeTo;
  final TransferableTypedData positions;
}

final class _IsolateStepMsg {
  const _IsolateStepMsg({required this.revision, required this.dt});

  final int revision;
  final double dt;
}

final class _IsolateResultMsg {
  const _IsolateResultMsg({
    required this.revision,
    required this.positions,
    required this.settled,
  });

  final int revision;
  final TransferableTypedData positions;
  final bool settled;
}

void _layoutIsolateEntry(SendPort mainSendPort) {
  final port = ReceivePort();
  mainSendPort.send(port.sendPort);

  final solver = _BarnesHutSolver();
  var activeRevision = -1;

  port.listen((dynamic message) {
    if (message is _IsolateTopologyMsg) {
      activeRevision = message.revision;
      final pos = message.positions.materialize().asFloat32List();
      solver.configure(
        nodeCount: message.nodeCount,
        tiers: message.tiers,
        lobeOwner: message.lobeOwner,
        edgeFrom: message.edgeFrom,
        edgeTo: message.edgeTo,
        initialPositions: pos,
      );
      return;
    }

    if (message is _IsolateStepMsg) {
      if (message.revision != activeRevision) {
        return;
      }
      final settled = solver.step(dt: message.dt, iterations: 1);
      final out = Float32List.fromList(solver.positions);
      mainSendPort.send(
        _IsolateResultMsg(
          revision: activeRevision,
          positions: TransferableTypedData.fromList([out]),
          settled: settled,
        ),
      );
    }
  });
}
