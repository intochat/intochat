part of 'conversation_controller.dart';

extension _ConversationControllerDeltas on ConversationController {
  void _onDelta(Map<String, dynamic> payload) {
    final parsed = parseTextDelta(payload);
    if (parsed == null || parsed.delta.isEmpty) return;

    final existing = _findMessage(parsed.entry);
    if (existing != null &&
        parseMessageStatus(existing.status) != WireMessageStatus.running) {
      return;
    }

    if (_pending == null || _pending!.entry != parsed.entry) {
      _queuedDeltas.clear();
      _healing = false;
      _healEpoch++;
      _pending = (entry: parsed.entry, text: existing?.text ?? '');
    }

    if (_healing) {
      _queuedDeltas.add(parsed);
      return;
    }

    final current = _pending!.text;
    if (parsed.at > current.length) {
      _queuedDeltas.add(parsed);
      unawaited(_healGap(parsed.entry));
      return;
    }

    if (_applyDelta(parsed)) {
      _notify();
    }
  }

  bool _applyDelta(WireTextDelta delta) {
    final pending = _pending;
    if (pending == null || pending.entry != delta.entry) return false;
    final current = pending.text;
    if (delta.at == current.length) {
      _pending = (entry: pending.entry, text: '$current${delta.delta}');
      return true;
    }
    if (delta.at < current.length) {
      final overlap = current.length - delta.at;
      if (overlap < delta.delta.length) {
        final suffix = delta.delta.substring(overlap);
        _pending = (entry: pending.entry, text: '$current$suffix');
        return true;
      }
    }
    return false;
  }

  Future<void> _healGap(String entry) async {
    final reader = _readConversation;
    if (reader == null) {
      _queuedDeltas.clear();
      return;
    }
    _healing = true;
    final epoch = _healEpoch;
    try {
      final view = await reader();
      if (_disposed || epoch != _healEpoch) return;
      final reply = parseActiveConversationReply(view, entry);
      var changed = false;
      if (reply != null &&
          _pending != null &&
          _pending!.entry == entry &&
          reply.length > _pending!.text.length) {
        _pending = (entry: entry, text: reply);
        changed = true;
      }
      _queuedDeltas.sort((a, b) => a.at.compareTo(b.at));
      final queued = List<WireTextDelta>.of(_queuedDeltas);
      _queuedDeltas.clear();
      for (final delta in queued) {
        if (_applyDelta(delta)) changed = true;
      }
      if (changed) _notify();
    } catch (_) {
      if (epoch == _healEpoch) {
        _queuedDeltas.clear();
      }
    } finally {
      if (epoch == _healEpoch) {
        _healing = false;
      }
    }
  }

}
