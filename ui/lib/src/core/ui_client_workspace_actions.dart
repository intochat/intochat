part of 'ui_client.dart';

extension IntoChatOSUiClientWorkspaceActions on IntoChatOSUiClient {
  Future<UiNodePayload> readNode(
    String workspace,
    String kind,
    String name,
  ) async {
    final path = _nodePath(kind, name);
    final response = await _request(
      'GET',
      '/brains/${Uri.encodeComponent(workspace)}/apps/$path',
      timeout: const Duration(seconds: 30),
    );
    final Object? decoded = response.body.isEmpty
        ? null
        : jsonDecode(response.body);
    return UiNodePayload.fromDynamic(kind, decoded);
  }

  Future<Map<String, dynamic>> uiEvent(
    String workspace,
    UiAction action,
  ) async => switch (action) {
    ActAction() => _act(workspace, action),
    ConfirmationAction(:final planId, :final approve) => answerConfirmation(
      workspace,
      planId,
      approve: approve,
    ),
    WebBrowserAction() => webBrowser(workspace, action),
  };

  Future<Map<String, dynamic>> _act(String workspace, ActAction action) async {
    final response = await _request(
      'POST',
      '/brains/${Uri.encodeComponent(workspace)}/act',
      body: action.toRequestJson(),
      timeout: const Duration(seconds: 30),
    );
    return Map<String, dynamic>.from(jsonDecode(response.body) as Map);
  }

  Future<Map<String, dynamic>> answerConfirmation(
    String workspace,
    String planId, {
    required bool approve,
  }) async {
    final response = await _request(
      'POST',
      '/brains/${Uri.encodeComponent(workspace)}/confirmations/'
          '${planId.split('/').map(Uri.encodeComponent).join('/')}',
      body: {'approve': approve},
      timeout: const Duration(seconds: 30),
    );
    return _bodyMap(response.body);
  }

  Future<Map<String, dynamic>> webBrowser(
    String workspace,
    WebBrowserAction report,
  ) async {
    final response = await _request(
      'POST',
      '/brains/${Uri.encodeComponent(workspace)}/browsers/${report.action}',
      body: report.toRequestJson(),
      timeout: const Duration(seconds: 30),
    );
    return _bodyMap(response.body);
  }

  Future<Object?> connectorRequest(
    String workspaceId,
    String path, {
    Map<String, Object?>? body,
  }) {
    if (path.isNotEmpty) {
      throw ArgumentError.value(
        path,
        'path',
        'The connector route is the catalog only.',
      );
    }
    return jsonRequest('GET', '/connectors');
  }

  Future<Object?> workspaceConnectionsRequest(
    String workspaceId,
    String path, {
    Map<String, Object?>? body,
  }) => jsonRequest(
    body == null ? 'GET' : 'POST',
    '/brains/${Uri.encodeComponent(workspaceId)}/connections${path.isEmpty ? '' : '/$path'}',
    body,
  );

  Future<Object?> workspaceWindowsRequest(
    String workspaceId,
    String path, {
    Map<String, Object?>? body,
  }) => jsonRequest(
    body == null ? 'GET' : 'POST',
    '/brains/${Uri.encodeComponent(workspaceId)}/windows/$path',
    body,
  );
}

bool _isExplicitScreenAddress(String name) {
  final trimmed = name.trim();
  if (trimmed.isEmpty) return false;
  final parts = trimmed.split('/');
  return parts[0].startsWith('app.') ||
      (parts.length >= 2 && parts[1].startsWith('app.'));
}

String? _screenNeuronKey(String brainId, String name, {String? alias}) {
  String normalizeType(String screenType) =>
      screenType == 'app.vault' ? 'app.settings' : screenType;
  final trimmed = name.trim();
  if (trimmed.isEmpty) return null;
  final withoutView = trimmed.endsWith('/view')
      ? trimmed.substring(0, trimmed.length - 5)
      : trimmed;
  final parts = withoutView.split('/');
  if (parts.any((p) => p.isEmpty || p == '.' || p == '..')) return null;

  if (alias != null && alias.trim().isNotEmpty && !alias.contains('/')) {
    final cleanAlias = normalizeType(alias.trim());
    final scope =
        (parts.length >= 3 && parts[1] == 'apps') ||
            (parts.length >= 2 &&
                parts[0] != 'apps' &&
                !parts[0].startsWith('app.'))
        ? parts[0]
        : brainId;
    return scope.isEmpty ? '$cleanAlias/default' : '$scope/$cleanAlias/default';
  }

  if (parts.length == 3 && parts[1] == 'apps') {
    final screenType = normalizeType(
      parts[2].contains('.') ? parts[2] : 'app.${parts[2]}',
    );
    return '${parts[0]}/$screenType/default';
  }
  if (parts.length == 2 && parts[0] == 'apps') {
    final screenType = normalizeType(
      parts[1].contains('.') ? parts[1] : 'app.${parts[1]}',
    );
    return brainId.isEmpty
        ? '$screenType/default'
        : '$brainId/$screenType/default';
  }
  if (parts.length == 3 && parts[1].contains('.')) {
    return '${parts[0]}/${normalizeType(parts[1])}/${parts[2]}';
  }
  if (parts.length == 2 && parts[0].contains('.')) {
    final normalized = '${normalizeType(parts[0])}/${parts[1]}';
    return brainId.isEmpty ? normalized : '$brainId/$normalized';
  }
  if (parts.length == 2 && parts[1].contains('.')) {
    return '${parts[0]}/${normalizeType(parts[1])}/default';
  }
  if (parts.length == 1 && parts[0].contains('.')) {
    final screenType = normalizeType(parts[0]);
    return brainId.isEmpty
        ? '$screenType/default'
        : '$brainId/$screenType/default';
  }
  return null;
}

String _unitScreenKey(String brainId, String name) {
  final trimmed = name.trim();
  final parts = trimmed.split('/');
  if (parts.length == 3) return trimmed;
  if (parts.length == 2) {
    return parts[0] == brainId
        ? '$brainId/${parts[1]}/default'
        : (brainId.isEmpty ? trimmed : '$brainId/$trimmed');
  }
  return brainId.isEmpty ? '$trimmed/default' : '$brainId/$trimmed/default';
}

NeuronSignal _logSignalLatency(NeuronSignal signal) {
  developer.log(
    'neuron.latency ms=${DateTime.now().millisecondsSinceEpoch - signal.serverTimeMs} type=${signal.type} source=${signal.source}',
    name: 'intochatos.channel',
  );
  return signal;
}

Map<String, dynamic> _bodyMap(String body) => body.isEmpty
    ? <String, dynamic>{}
    : Map<String, dynamic>.from(jsonDecode(body) as Map);

String _nodePath(String kind, String name) {
  if (kind == 'child') {
    final at = name.indexOf('/apps/');
    final rest = at < 0 ? '' : name.substring(at + '/apps/'.length);
    final children = rest.indexOf('/children/');
    if (children <= 0) {
      throw ArgumentError.value(name, 'name', 'not an app child');
    }
    final path = rest
        .substring(children + '/children/'.length)
        .split('/')
        .map(Uri.encodeComponent)
        .join('/');
    return '${Uri.encodeComponent(rest.substring(0, children))}/children/$path';
  }
  return 'node?${Uri(queryParameters: {'kind': kind, 'name': name}).query}';
}
