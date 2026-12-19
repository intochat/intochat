part of 'ui_client.dart';

/// Server-reported authentication capabilities from `GET /auth/capabilities`.
final class AuthCapabilities {
  const AuthCapabilities({
    this.passwordLogin = true,
    this.selfRegister = false,
    this.googleSignIn = false,
    this.basicBootstrap = false,
    this.cloudAuth = false,
  });

  factory AuthCapabilities.fromJson(
    Map<String, dynamic> json, {
    bool cloudAuth = false,
  }) => AuthCapabilities(
    passwordLogin: json['passwordLogin'] != false,
    selfRegister: json['selfRegister'] == true,
    googleSignIn: json['googleSignIn'] == true,
    basicBootstrap: json['basicBootstrap'] == true,
    cloudAuth:
        cloudAuth ||
        json['cloudAuth'] == true ||
        (json['googleSignIn'] == true && json['basicBootstrap'] != true),
  );

  final bool passwordLogin;
  final bool selfRegister;
  final bool googleSignIn;
  final bool basicBootstrap;
  final bool cloudAuth;
}

/// Outcome of a Cloud `/auth/signup` or `/auth/login` step: either an
/// immediate sign-in (with an optional OS `/identity/external?t=...` redirect)
/// or an email/TOTP verification challenge (`202 Accepted`).
final class CloudAuthStepResult {
  const CloudAuthStepResult._({
    this.signedIn = false,
    this.redirectUrl,
    this.challengeId,
    this.isSignUpCode = false,
    this.methods = const ['email'],
  });

  const CloudAuthStepResult.signedIn({String? redirectUrl})
    : this._(signedIn: true, redirectUrl: redirectUrl);

  const CloudAuthStepResult.challenge({
    required String challengeId,
    required bool isSignUpCode,
    List<String> methods = const ['email'],
  }) : this._(
         challengeId: challengeId,
         isSignUpCode: isSignUpCode,
         methods: methods,
       );

  final bool signedIn;
  final String? redirectUrl;
  final String? challengeId;
  final bool isSignUpCode;
  final List<String> methods;
}

extension IntoChatOSUiClientAuth on IntoChatOSUiClient {
  /// Reads the anonymous `/auth/capabilities` manifest, falling back to safe
  /// host-inferred defaults when talking to an older or offline endpoint.
  Future<AuthCapabilities> readAuthCapabilities() async {
    try {
      final response = await _http
          .get(
            IntoChatOSUiClient.resolveHttpEndpointUri(
              baseUri,
              IntoChatOSUiClient.authCapabilitiesPath,
            ),
          )
          .timeout(const Duration(seconds: 5));
      if (response.statusCode == 200 && response.body.isNotEmpty) {
        final decoded = jsonDecode(response.body);
        if (decoded is Map<String, dynamic>) {
          return AuthCapabilities.fromJson(decoded);
        }
      }
    } catch (_) {
      // Fallback below.
    }
    final loopback =
        baseUri.scheme == 'unix' ||
        const ['localhost', '127.0.0.1', '::1', '[::1]'].contains(baseUri.host);
    return AuthCapabilities(
      passwordLogin: true,
      selfRegister: loopback,
      googleSignIn: false,
      basicBootstrap: true,
    );
  }

  /// Exchanges a web `#presence=<token>` fragment proof for an `HttpOnly; SameSite=Strict`
  /// `IntoChatPresence` cookie before probing the kernel session.
  Future<void> exchangeLocalPresence(String token) async {
    if (token.isEmpty) return;
    await _request(
      'POST',
      IntoChatOSUiClient.localPresencePath,
      body: {'token': token},
      timeout: const Duration(seconds: 10),
    );
  }

  /// Probes the kernel's gated `/auth/check`.
  ///
  /// Returns true when the kernel accepts the attached credentials — including
  /// the ungated case, where the endpoint is absent and any request already
  /// succeeds. Returns false only on an explicit 401, so a wrong password is
  /// distinguishable from an unreachable kernel, which throws.
  Future<bool> checkAuth() async {
    final uri = IntoChatOSUiClient.resolveHttpEndpointUri(
      baseUri,
      IntoChatOSUiClient.authCheckPath,
    );
    final streamed = await _http.send(http.Request('GET', uri));
    final response = await http.Response.fromStream(streamed);
    if (response.statusCode == 401) {
      return false;
    }
    if (response.statusCode == 204 || response.statusCode == 404) {
      return true;
    }
    throw StateError(
      'auth check failed: ${response.statusCode} ${response.body}',
    );
  }

  /// True when the active session is an ephemeral / guest brain, either explicitly flagged
  /// by the session payload, stamped as the `guest` app, or carrying the reserved `try-`
  /// guest principal prefix. Note: a promoted in-place brain keeps its `try-` brain ID while
  /// its `principalId` becomes durable (`ext-...`) and `residency.isEphemeral` becomes `false`.
  bool get isGuestSession {
    if (sessionAppId == 'guest' || (principalId?.startsWith('try-') ?? false)) {
      return true;
    }
    if (explicitEphemeralResidency != null) {
      return explicitEphemeralResidency!;
    }
    if (principalId != null && principalId!.isNotEmpty) {
      return isEphemeralSession;
    }
    return isEphemeralSession || (defaultBrainId?.startsWith('try-') ?? false);
  }

  ///Remaining lifetime of the guest session when the server reported an expiration time.
  Duration? get guestRemaining {
    final expires = guestExpiresAt;
    if (expires == null) return null;
    final diff = expires.difference(DateTime.now().toUtc());
    return diff.isNegative ? Duration.zero : diff;
  }

  void _useSession(Map<String, dynamic> session) {
    principalId = session['principalId'] as String;
    accountId = session['accountId'] as String;
    defaultBrainId = session['brainId'] as String;
    sessionAppId = session['appId'] as String?;
    displayName = (session['displayName'] as String?)?.trim();
    email = (session['email'] as String?)?.trim();
    avatarUrl = (session['avatarUrl'] as String?)?.trim();
    authMethod = (session['amr'] as String?)?.trim();
    identityProvider = (session['idp'] as String?)?.trim();
    topology = (session['topology'] as String?)?.trim();
    final residency = session['residency'];
    final residencyMap = residency is Map
        ? Map<String, dynamic>.from(residency)
        : null;
    final rawEphemeral =
        residencyMap?['isEphemeral'] ??
        session['isEphemeral'] ??
        session['isGuest'];
    explicitEphemeralResidency = rawEphemeral is bool ? rawEphemeral : null;
    isEphemeralSession = explicitEphemeralResidency ?? false;
    guestExpiresAt = isEphemeralSession
        ? _parseGuestExpiry(session, residencyMap)
        : null;
    workspaceIdentity = '$principalId|$accountId';
  }

  Future<void> readSession() async {
    final response = await _request(
      'GET',
      '/identity/session',
      timeout: const Duration(seconds: 10),
    );
    if (response.statusCode == 200 && response.body.isNotEmpty) {
      _useSession(jsonDecode(response.body) as Map<String, dynamic>);
    }
  }

  Future<void> signIn(
    String username,
    String password, {
    bool register = false,
  }) async {
    final response = await _request(
      'POST',
      register ? '/identity/register' : '/identity/login',
      body: {'principalId': username, 'password': password},
      timeout: const Duration(seconds: 60),
    );
    _useSession(jsonDecode(response.body) as Map<String, dynamic>);
  }

  /// Begins Cloud sign-up (`POST /auth/signup`) or sign-in (`POST /auth/login`),
  /// returning either a completed sign-in (with OS external-ticket redirect URL
  /// when fronted by IntoChat Cloud) or a pending verification code challenge.
  Future<CloudAuthStepResult> beginCloudAuth(
    String email,
    String password, {
    bool register = false,
    String returnUrl = '/',
  }) async {
    final encodedReturn = Uri.encodeQueryComponent(returnUrl);
    final path = register
        ? '/auth/signup?returnUrl=$encodedReturn'
        : '/auth/login?returnUrl=$encodedReturn';
    final body = register
        ? <String, Object?>{
            'email': email,
            'password': password,
            'consent': true,
          }
        : <String, Object?>{'email': email, 'password': password};
    final response = await _request(
      'POST',
      path,
      body: body,
      timeout: const Duration(seconds: 60),
    );
    return _parseCloudAuthResponse(response, isSignUpCode: register);
  }

  /// Verifies a 6-digit email or TOTP code for an active Cloud sign-up or login challenge.
  Future<CloudAuthStepResult> verifyCloudAuthCode({
    required String challengeId,
    required String code,
    required bool isSignUpCode,
    String method = 'email',
    String returnUrl = '/',
  }) async {
    final encodedReturn = Uri.encodeQueryComponent(returnUrl);
    final encodedId = Uri.encodeComponent(challengeId);
    final path = isSignUpCode
        ? '/auth/codes/$encodedId/verify?returnUrl=$encodedReturn'
        : '/auth/login/challenges/$encodedId/verify?returnUrl=$encodedReturn';
    final body = isSignUpCode
        ? <String, Object?>{'code': code}
        : <String, Object?>{'method': method, 'code': code};
    final response = await _request(
      'POST',
      path,
      body: body,
      timeout: const Duration(seconds: 60),
    );
    return _parseCloudAuthResponse(response, isSignUpCode: false);
  }

  CloudAuthStepResult _parseCloudAuthResponse(
    http.Response response, {
    required bool isSignUpCode,
  }) {
    final decoded = response.body.isNotEmpty
        ? Map<String, dynamic>.from(jsonDecode(response.body) as Map)
        : const <String, dynamic>{};
    if (response.statusCode == 202) {
      final challengeId =
          (decoded['challengeId'] ?? decoded['codeId']) as String?;
      if (challengeId == null || challengeId.isEmpty) {
        throw StateError('Verification challenge missing identifier.');
      }
      final rawMethods = decoded['methods'];
      final methods = rawMethods is List
          ? [for (final item in rawMethods) item.toString()]
          : const ['email'];
      return CloudAuthStepResult.challenge(
        challengeId: challengeId,
        isSignUpCode: isSignUpCode && decoded['challengeId'] == null,
        methods: methods,
      );
    }
    final redirect = decoded['redirect'] as String?;
    if (decoded['principalId'] is String &&
        decoded['accountId'] is String &&
        decoded['brainId'] is String &&
        redirect == null) {
      _useSession(decoded);
    }
    return CloudAuthStepResult.signedIn(redirectUrl: redirect);
  }

  /// Creates an owned workspace; clients never choose or claim an existing id.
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

  /// The brains the signed-in person is in, with their kind.
  Future<List<BrainEntry>> listBrains() async {
    final body = await _tableRequest('GET', '/identity/brains');
    return (body as List)
        .map(
          (item) => BrainEntry.fromJson(Map<String, dynamic>.from(item as Map)),
        )
        .toList();
  }

  /// Switches the active OS session cookie to [brainId] under [targetAccountId]
  /// (`POST /identity/session/brain`) and refreshes session metadata.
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
    // When fronted by IntoChat Cloud, also revoke & clear the control-plane
    // `intochat_cloud` cookie on the same origin (best-effort; 404 on local installs).
    try {
      await _http
          .post(
            IntoChatOSUiClient.resolveHttpEndpointUri(baseUri, '/auth/logout'),
          )
          .timeout(const Duration(seconds: 5));
    } catch (_) {
      // Standalone OS installs do not map `/auth/logout`.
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

  /// Stores [value] as the signed-in person's secret [name] and returns only
  /// its reference (`secret://{owner}/{name}`), which a form submits.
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

  /// Mints a one-time SSO launch ticket for an internal WebView route on this
  /// Kernel origin (e.g. `/orleans/`, `/devui/`, `/widgetbook/`).
  ///
  /// Returns the relative enter URL (e.g. `/auth/webview-enter?ticket=...`),
  /// or `null` when the endpoint is unavailable or the request fails.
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
