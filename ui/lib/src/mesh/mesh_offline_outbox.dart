import 'mesh_models.dart';

typedef MeshMutationDispatcher = Future<bool> Function(
  OfflineMutationEntry entry,
);

final class MeshOfflineOutbox {
  final List<OfflineMutationEntry> _queue = <OfflineMutationEntry>[];
  final Set<String> _seenIds = <String>{};

  List<OfflineMutationEntry> get pending =>
      List<OfflineMutationEntry>.unmodifiable(_queue);

  int get length => _queue.length;

  bool get isEmpty => _queue.isEmpty;

  bool containsMutation(String mutationId) => _seenIds.contains(mutationId);

  bool enqueue(OfflineMutationEntry entry) {
    if (entry.mutationId.trim().isEmpty || !_seenIds.add(entry.mutationId)) {
      return false;
    }
    _queue.add(entry);
    return true;
  }

  Future<OutboxFlushed> flush(
    MeshMutationDispatcher dispatch, {
    DateTime Function()? clock,
  }) async {
    var flushedCount = 0;
    while (_queue.isNotEmpty) {
      final next = _queue.first;
      final ok = await dispatch(next);
      if (!ok) {
        break;
      }
      _queue.removeAt(0);
      flushedCount++;
    }
    final now = (clock ?? () => DateTime.now().toUtc())();
    return OutboxFlushed(
      flushedCount: flushedCount,
      remainingCount: _queue.length,
      occurredAtUtc: now,
    );
  }

  void clear() {
    _queue.clear();
    _seenIds.clear();
  }
}
