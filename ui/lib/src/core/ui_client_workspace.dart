part of 'ui_client.dart';

extension IntoChatOSUiClientWorkspace on IntoChatOSUiClient {
  NeuronWatchMux watches(String brainId) =>
      _watches[brainId] ??= NeuronWatchMux(() => channel, brainId);

  Stream<NeuronSignal> watchNode(String brainId, String kind, String name) {
    if (kind == 'screen' ||
        (kind == 'view' && _isExplicitScreenAddress(name))) {
      final source =
          _screenNeuronKey(brainId, name) ?? _unitScreenKey(brainId, name);
      return watches(brainId)
          .watch(
            WatchSourceSpec(IntoChatOSUiClient.screenContract, source, const [
              IntoChatOSUiClient.screenChangedSignal,
            ]),
          )
          .map(_logSignalLatency);
    }
    final contract = NodeContracts.of(kind);
    final source = !name.startsWith('$brainId/') ? '$brainId/$name' : name;
    final signals = kind == 'confirmation'
        ? ['ConfirmationRequested', 'ConfirmationResolved']
        : [contract.changed];
    return watches(brainId)
        .watch(WatchSourceSpec(contract.contract, source, signals))
        .map(_logSignalLatency);
  }

  Future<List<InstalledAppSummary>> listInstalledApps(String workspace) async {
    final body = await _tableRequest(
      'GET',
      '/brains/${Uri.encodeComponent(workspace)}/apps',
    );
    return (body as List)
        .map(
          (item) => InstalledAppSummary.fromJson(
            Map<String, dynamic>.from(item as Map),
          ),
        )
        .toList();
  }

  Future<String> requestApp(
    String brainId,
    String appId,
    String operation,
    String input,
  ) async {
    final body = await jsonRequest(
      'POST',
      IntoChatOSUiClient.appRequestPath(brainId, appId),
      {'operation': operation, 'input': input},
    );
    return (body as Map)['requestId'] as String;
  }

  Future<WorkspaceSnapshot> readWorkspace(
    String workspaceId, {
    Future<void>? cancelled,
  }) async => WorkspaceSnapshot.fromJson(
    Map<String, dynamic>.from(
      await _tableRequest(
        'GET',
        '/brains/${Uri.encodeComponent(workspaceId)}',
        cancelled: cancelled,
      ) as Map,
    ),
  );

  Future<WorkspaceSnapshot> showNeuron(
    String workspace,
    String key,
    String operationId,
    int expectedRevision,
  ) => _navigateNeuron(workspace, 'show', operationId, expectedRevision, key);

  Future<WorkspaceSnapshot> homeNeuron(
    String workspace,
    String operationId,
    int expectedRevision,
  ) => _navigateNeuron(workspace, 'home', operationId, expectedRevision);

  Future<WorkspaceSnapshot> _navigateNeuron(
    String workspace,
    String command,
    String operationId,
    int expectedRevision, [
    String? key,
  ]) async => WorkspaceSnapshot.fromJson(
    Map<String, dynamic>.from(
      await _tableRequest(
        'POST',
        '/brains/${Uri.encodeComponent(workspace)}/$command',
        body: {
          'app': ?key,
          'operationId': operationId,
          'expectedRevision': expectedRevision,
        },
      ) as Map,
    ),
  );

  Stream<List<JournalTailSignal>> watchJournal(
    String brainId, {
    int since = 0,
  }) => JournalTailClient(
    baseUri: baseUri,
    httpClient: _http,
  ).watch(brainId, since: since);

  Future<ComputeSummary> readCompute(
    String brainId, {
    String by = 'app',
    DateTime? since,
  }) async {
    final query = Uri(
      queryParameters: {'by': by, 'since': ?since?.toUtc().toIso8601String()},
    ).query;
    return ComputeSummary.fromJson(
      Map<String, dynamic>.from(
        await _tableRequest(
          'GET',
          '/brains/${Uri.encodeComponent(brainId)}/compute?$query',
        ) as Map,
      ),
    );
  }

  Future<ComputeTracePage> readComputeTrace(
    String brainId,
    String traceId, {
    int take = 100,
    String? continuationToken,
  }) async {
    if (take < 1 || take > 500) {
      throw ArgumentError.value(take, 'take', 'Must be between 1 and 500.');
    }
    final query = Uri(
      queryParameters: {
        'take': '$take',
        'continuationToken': ?continuationToken,
      },
    ).query;
    return ComputeTracePage.fromJson(
      Map<String, dynamic>.from(
        await _tableRequest(
          'GET',
          '/brains/${Uri.encodeComponent(brainId)}/compute/traces/${Uri.encodeComponent(traceId)}?$query',
        ) as Map,
      ),
    );
  }

  Future<Map<String, dynamic>> appRequest(
    String workspace,
    String path, {
    Map<String, Object?>? body,
  }) async {
    final response = await _request(
      body == null ? 'GET' : 'POST',
      '/brains/${Uri.encodeComponent(workspace)}/apps/$path',
      body: body,
      timeout: const Duration(seconds: 30),
    );
    return Map<String, dynamic>.from(jsonDecode(response.body) as Map);
  }

  Future<DesktopShellProjection> readDesktopProjection(
    String workspace,
  ) async => DesktopShellProjection.fromJson(
    await appRequest(workspace, 'desktop/projection'),
  );

  Future<Map<String, dynamic>> workspaceCommand(
    String workspace, {
    required String operation,
    String? appId,
    String? windowId,
    String? target,
    int? tabIndex,
    bool? pinned,
  }) async {
    final response = await _request(
      'POST',
      '/brains/${Uri.encodeComponent(workspace)}/workspace/command',
      body: {
        'operation': operation,
        'appId': ?appId,
        'windowId': ?windowId,
        'target': ?target,
        'tabIndex': ?tabIndex,
        'pinned': ?pinned,
      },
      timeout: const Duration(seconds: 30),
    );
    return response.body.isEmpty
        ? const <String, dynamic>{}
        : Map<String, dynamic>.from(jsonDecode(response.body) as Map);
  }

  Future<void> setCompanionMascot(String workspace, String mascotId) async {
    await _request(
      'POST',
      '/brains/${Uri.encodeComponent(workspace)}/companion/mascot',
      body: {'mascotId': mascotId},
      timeout: const Duration(seconds: 30),
    );
  }

  Future<void> setCompanionEnabled(String workspace, bool enabled) async {
    await _request(
      'POST',
      '/brains/${Uri.encodeComponent(workspace)}/companion/enabled',
      body: {'enabled': enabled},
      timeout: const Duration(seconds: 30),
    );
  }

}
