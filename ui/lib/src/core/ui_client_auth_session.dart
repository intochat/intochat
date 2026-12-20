part of 'ui_client.dart';

extension IntoChatOSUiClientAuthSession on IntoChatOSUiClient {
  Future<String> createWorkspace() async {
    final response = await _request(
      'POST',
      '/identity/brains',
      body: const {},
      timeout: const Duration(seconds: 60),
    );
    return (jsonDecode(response.body) as Map<String, dynamic>)['brainId']
        as String;
  }

  Future<List<BrainEntry>> listBrains() async {
    final body = await _tableRequest('GET', '/identity/brains');
    return (body as List)
        .map(
          (item) => BrainEntry.fromJson(Map<String, dynamic>.from(item as Map)),
        )
        .toList();
  }

  Future<void> selectSessionBrain(
    String brainId, {
    String? targetAccountId,
  }) async {
    final effectiveAccount = targetAccountId ?? accountId;
    if (effectiveAccount == null || effectiveAccount.isEmpty) {
      throw StateError('Sign in before switching workspaces.');
    }
    await _request(
      'POST',
      '/identity/session/brain',
      body: {'accountId': effectiveAccount, 'brainId': brainId},
      timeout: const Duration(seconds: 15),
    );
    await readSession();
  }

  Future<void> signOut() async {
    await _request(
      'POST',
      '/identity/logout',
      timeout: const Duration(seconds: 10),
    );
    try {
      await _http
          .post(
            IntoChatOSUiClient.resolveHttpEndpointUri(baseUri, '/auth/logout'),
          )
          .timeout(const Duration(seconds: 5));
    } catch (_) {
    }
  }

  Future<void> signInLocalAccount(String username, String password) async {
    final isLocalLoopback =
        baseUri.scheme == 'unix' ||
        (['localhost', '127.0.0.1', '::1', '[::1]'].contains(baseUri.host) &&
            ['http', 'https'].contains(baseUri.scheme));
    if (!isLocalLoopback) {
      throw StateError('Local accounts require a loopback server.');
    }
    http.Response response;
    try {
      response = await _request(
        'POST',
        '/identity/login',
        body: {'principalId': username, 'password': password},
        timeout: const Duration(seconds: 60),
      );
    } on UiRequestException catch (error) {
      if (error.statusCode != 401) rethrow;
      response = await _request(
        'POST',
        '/identity/register',
        body: {'principalId': username, 'password': password},
        timeout: const Duration(seconds: 60),
      );
    }
    final Object? session;
    try {
      session = jsonDecode(response.body);
    } on FormatException {
      throw StateError('Local sign-in did not return a valid session.');
    }
    if (session is! Map<String, dynamic> ||
        session['principalId'] != username ||
        session['accountId'] is! String ||
        (session['accountId'] as String).isEmpty ||
        session['brainId'] is! String ||
        (session['brainId'] as String).isEmpty) {
      throw StateError('Local sign-in did not return the requested account.');
    }
    _useSession(session);
  }

  Future<Map<String, dynamic>> storeSecret(
    String name,
    String label,
    String value,
  ) async {
    final owner = principalId;
    if (owner == null) {
      throw StateError('Sign in before storing a secret.');
    }
    final response = await _request(
      'POST',
      '/secrets/${Uri.encodeComponent(owner)}',
      body: {'name': name, 'label': label, 'value': value},
      timeout: const Duration(seconds: 30),
    );
    return response.body.isEmpty
        ? <String, dynamic>{}
        : Map<String, dynamic>.from(jsonDecode(response.body) as Map);
  }

  Future<String> storeSecretReference(
    String name,
    String label,
    String value,
  ) async {
    final secret = await storeSecret(name, label, value);
    final reference = secret['reference'];
    if (reference is! String || reference.isEmpty) {
      throw StateError('The vault returned no secret reference.');
    }
    return reference;
  }

  Future<String?> mintWebViewTicket(String targetPath) async {
    final trimmed = targetPath.trim();
    if (!trimmed.startsWith('/') ||
        trimmed.startsWith('//') ||
        trimmed.startsWith(r'/\')) {
      return null;
    }
    try {
      final response = await _http
          .post(
            IntoChatOSUiClient.resolveHttpEndpointUri(
              baseUri,
              IntoChatOSUiClient.webViewTicketPath,
            ),
            headers: const {'content-type': 'application/json'},
            body: jsonEncode({'target': trimmed}),
          )
          .timeout(const Duration(seconds: 5));
      if (response.statusCode != 200) {
        return null;
      }
      final decoded = jsonDecode(response.body);
      if (decoded is Map<String, dynamic>) {
        final enterUrl = decoded['enterUrl'];
        if (enterUrl is String &&
            enterUrl.startsWith('/') &&
            !enterUrl.startsWith('//')) {
          return enterUrl;
        }
      }
      return null;
    } catch (_) {
      return null;
    }
  }
}

DateTime? _parseGuestExpiry(
  Map<String, dynamic> session, [
  Map<String, dynamic>? residency,
]) {
  final ttlSeconds = residency?['ttlSeconds'];
  if (ttlSeconds is num) {
    return DateTime.now().toUtc().add(Duration(seconds: ttlSeconds.round()));
  }
  final expiresAt = residency?['expiresAt'] ?? session['expiresAt'];
  if (expiresAt is String && expiresAt.isNotEmpty) {
    return DateTime.tryParse(expiresAt)?.toUtc();
  }
  if (expiresAt is num) {
    return DateTime.fromMillisecondsSinceEpoch(
      (expiresAt * 1000).round(),
      isUtc: true,
    );
  }
  final remainingSeconds = session['remainingSeconds'];
  if (remainingSeconds is num) {
    return DateTime.now().toUtc().add(
      Duration(seconds: remainingSeconds.round()),
    );
  }
  return null;
}
