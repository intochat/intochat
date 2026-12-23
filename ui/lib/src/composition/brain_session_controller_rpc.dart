part of 'brain_session_controller.dart';

(String targetBrain, String scopedKey) _resolveBrainScopedTarget(
  String defaultBrainId,
  String rawKey,
) {
  final clean = rawKey.trim();
  if (clean.startsWith('$defaultBrainId/')) {
    return (defaultBrainId, clean);
  }
  final firstSlash = clean.indexOf('/');
  if (firstSlash > 0) {
    final rest = clean.substring(firstSlash + 1);
    if (rest.startsWith('conversation/conversations/')) {
      final hostBrain = clean.substring(0, firstSlash);
      final innerKey = rest.substring('conversation/'.length);
      return (hostBrain, '$hostBrain/$innerKey');
    }
    if (rest.startsWith('social.posts/')) {
      final hostBrain = clean.substring(0, firstSlash);
      final innerKey = rest.substring('social.posts/'.length);
      return (hostBrain, '$hostBrain/$innerKey');
    }
  }
  return (defaultBrainId, '$defaultBrainId/$clean');
}

extension BrainSessionRpcExtension on BrainSessionController {
  Future<void> patchPreferences(Map<String, dynamic> patch) async {
    await callNeuron(
      BrainSessionController._settingsContract,
      'settings',
      'Patch',
      [patch],
    );
  }

  Future<UiNodePayload> loadNode(String kind, String name) {
    if (_loadNodeOverride != null) return _loadNodeOverride(kind, name);
    final client = _client;
    if (client == null) {
      return Future.error(StateError('No UI client configured for loadNode.'));
    }
    return client.readNode(_brainId, kind, name);
  }

  Stream<void> watchNode(String kind, String name) {
    if (_watchNodeOverride != null) return _watchNodeOverride(kind, name);
    final client = _client;
    if (client == null || !client.grpcLive) return const Stream.empty();
    return client.watchNode(_brainId, kind, name).map((_) {});
  }

  Stream<Map<String, dynamic>> watchSignal(
    String contract,
    String key,
    String signal,
  ) {
    if (_watchSignalOverride != null) {
      return _watchSignalOverride(contract, key, signal);
    }
    final client = _client;
    if (client == null || !client.grpcLive) return const Stream.empty();
    final (targetBrain, scopedKey) = _resolveBrainScopedTarget(_brainId, key);
    if (targetBrain != _brainId) {
      return const Stream.empty();
    }
    return client
        .watches(targetBrain)
        .watch(WatchSourceSpec(contract, scopedKey, [signal]))
        .map((s) => s.payload);
  }

  Future<Map<String, dynamic>?> callNeuron(
    String contract,
    String key,
    String method,
    List<Object?> args,
  ) {
    if (_callNeuronOverride != null) {
      return _callNeuronOverride(contract, key, method, args);
    }
    final client = _client;
    if (client == null) return Future.value(null);
    final (targetBrain, scopedKey) = _resolveBrainScopedTarget(_brainId, key);
    return client.channel.call(targetBrain, contract, scopedKey, method, args);
  }

  Future<String> sendSignal(
    String signalName,
    Map<String, Object?> payload,
  ) {
    if (_sendSignalOverride != null) {
      return _sendSignalOverride(signalName, payload);
    }
    final client = _client;
    if (client == null) return Future.value('');
    return client.channel.sendSignal(_brainId, signalName, payload);
  }

  Future<Map<String, dynamic>?> askSignal(
    String requestSignalName,
    Map<String, Object?> payload,
    String expectedReplySignalName,
  ) {
    if (_askSignalOverride != null) {
      return _askSignalOverride(
        requestSignalName,
        payload,
        expectedReplySignalName,
      );
    }
    final client = _client;
    if (client == null) return Future.value(null);
    return client.channel.askSignal(
      _brainId,
      requestSignalName,
      payload,
      expectedReplySignalName,
    );
  }

  Future<Map<String, dynamic>?> readContract(
    String contract,
    String key,
    String method,
  ) {
    if (_readContractOverride != null) {
      return _readContractOverride(contract, key, method);
    }
    final client = _client;
    if (client == null) return Future.value(null);
    final scopedKey = key.startsWith('$_brainId/') ? key : '$_brainId/$key';
    return client.channel.call(_brainId, contract, scopedKey, method, const []);
  }

  Future<Object?> sendAction(UiAction action) {
    if (_onActionOverride != null) return _onActionOverride(action);
    final client = _client;
    if (client == null) return Future.value(null);
    return client.uiEvent(_brainId, action);
  }

  Future<void> requestApp(String app, String operation, String input) async {
    if (_requestAppOverride != null) {
      await _requestAppOverride(app, operation, input);
      return;
    }
    final client = _client;
    if (client == null) return;
    await client.requestApp(_brainId, app, operation, input);
  }

  void activate(ShellActivation activation) =>
      _onActivateCallback?.call(activation);

  Stream<List<JournalTailSignal>> Function()? journalFor(String view) {
    final watchJournal =
        _journalOverride ??
        (_client == null
            ? null
            : (String b, int since) => _client.watchJournal(b, since: since));
    if (watchJournal == null ||
        (_readContractOverride == null && _client == null) ||
        (_brainId.isNotEmpty &&
            view.isNotEmpty &&
            view.contains('/') &&
            !view.startsWith('$_brainId/'))) {
      return null;
    }
    final brain = _brainId;
    return () {
      StreamSubscription<List<JournalTailSignal>>? sub;
      var cancelled = false;
      late StreamController<List<JournalTailSignal>> controller;
      controller = StreamController<List<JournalTailSignal>>(
        onListen: () async {
          Object? head;
          try {
            head = (await readContract(
              BrainSessionController._debuggerContract,
              'creator/reads',
              'Head',
            ))?['value'];
          } catch (_) {
            if (!controller.isClosed) await controller.close();
            return;
          }
          if (cancelled || head is! num) {
            if (!controller.isClosed) await controller.close();
            return;
          }
          sub = watchJournal(brain, head.toInt()).listen(
            controller.add,
            onError: controller.addError,
            onDone: () {
              if (!controller.isClosed) controller.close();
            },
          );
        },
        onCancel: () {
          cancelled = true;
          final active = sub;
          sub = null;
          return active?.cancel();
        },
      );
      return controller.stream;
    };
  }
}
