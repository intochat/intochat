part of 'ui_client.dart';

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

  Future<void> exchangeLocalPresence(String token) async {
    if (token.isEmpty) return;
    await _request(
      'POST',
      IntoChatOSUiClient.localPresencePath,
      body: {'token': token},
      timeout: const Duration(seconds: 10),
    );
  }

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

}
