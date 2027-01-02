import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:http/http.dart' as http;

import 'package:intochat_os_flutter_shell/runtime/transport/neuron_channel.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/sse_client.dart';
import 'package:intochat_os_flutter_shell/runtime/window/window_spec.dart';

final class DesktopAppTile {
  const DesktopAppTile({
    required this.id,
    required this.title,
    this.icon,
    this.category,
  });
  final String id;
  final String title;
  final String? icon;
  final String? category;
}

final class ArtCraftStudioStatus {
  const ArtCraftStudioStatus({
    required this.studioId,
    required this.installed,
    this.version,
    this.isDownloading = false,
    this.progress = 0.0,
    this.state = 'not-installed',
    this.message,
    this.error,
  });

  factory ArtCraftStudioStatus.fromJson(
    String studioId,
    Map<String, dynamic> map,
  ) => ArtCraftStudioStatus(
    studioId: map['studioId']?.toString() ?? studioId,
    installed: map['installed'] == true,
    version: map['version']?.toString(),
    isDownloading: map['isDownloading'] == true,
    progress: (map['progress'] as num?)?.toDouble() ?? 0.0,
    state: map['state']?.toString() ?? 'not-installed',
    message: map['message']?.toString(),
    error: map['error']?.toString(),
  );

  final String studioId;
  final bool installed;
  final String? version;
  final bool isDownloading;
  final double progress;
  final String state;
  final String? message;
  final String? error;
}

final class LeasedFileException implements Exception {
  const LeasedFileException({
    required this.statusCode,
    required this.message,
    this.leaseFolder,
  });
  final int statusCode;
  final String message;
  final String? leaseFolder;
  @override
  String toString() => message;
}

final class KernelClient {
  KernelClient({
    required this.baseUri,
    this.presenceToken,
    http.Client? httpClient,
    NeuronLink? neuronLink,
    this.autoAuthenticate = true,
  }) : _http = httpClient ?? http.Client(),
       _ownsHttp = httpClient == null,
       _link = neuronLink;

  final Uri baseUri;
  final String? presenceToken;
  final bool autoAuthenticate;
  final http.Client _http;
  final bool _ownsHttp;
  final Map<String, String> _cookies = {};
  NeuronLink? _link;
  SseClient? _sse;
  Future<bool>? _authFuture;

  Future<bool> ensureAuthenticated() => !autoAuthenticate
      ? Future.value(false)
      : (_authFuture ??= authenticateLocalPresence());

  String brainId = 'local';
  String? principalId;
  String? displayName;

  NeuronLink get neurons => _link ??= NeuronChannel(
    baseUri,
    httpClient: _http,
    sessionHeaders: _authHeaders,
  );

  Map<String, String> _authHeaders() => {
    if (presenceToken != null && presenceToken!.isNotEmpty)
      'x-intochat-presence': presenceToken!,
    if (!kIsWeb && _cookies.isNotEmpty)
      'cookie': _cookies.entries.map((e) => '${e.key}=${e.value}').join('; '),
  };

  Map<String, String> mediaHeaders() => _authHeaders();
  String resolveMediaUri(String uri) =>
      uri.startsWith('/') && !uri.startsWith('//') ? baseUri.resolve(uri).toString() : uri;

  void _captureCookies(http.Response response) {
    final setCookie = response.headers['set-cookie'];
    if (setCookie == null || setCookie.isEmpty) return;
    for (final part in setCookie.split(',')) {
      final first = part.split(';').first.trim();
      final eq = first.indexOf('=');
      if (eq > 0) {
        _cookies[first.substring(0, eq).trim()] = first
            .substring(eq + 1)
            .trim();
      }
    }
  }

  Future<bool> authenticateLocalPresence() async {
    if (presenceToken != null && presenceToken!.isNotEmpty) {
      try {
        final res = await _http
            .post(
              baseUri.resolve('/auth/local-presence'),
              headers: {
                'content-type': 'application/json',
                'x-intochat-presence': presenceToken!,
              },
              body: jsonEncode({'token': presenceToken}),
            )
            .timeout(const Duration(seconds: 15));
        _captureCookies(res);
      } catch (_) {}
    }
    try {
      final session = await _http
          .get(baseUri.resolve('/identity/session'), headers: _authHeaders())
          .timeout(const Duration(seconds: 15));
      _captureCookies(session);
      if (session.statusCode == 200 && session.body.isNotEmpty) {
        final map = jsonDecode(session.body);
        if (map is Map) {
          final b = (map['brainId'] ?? map['defaultBrainId'])
              ?.toString()
              .trim();
          if (b != null && b.isNotEmpty) brainId = b;
          principalId = map['principalId']?.toString();
          displayName = map['displayName']?.toString();
          return true;
        }
      }
    } catch (_) {}
    return false;
  }

  Future<Map<String, dynamic>?> readScreenView(String appId) async {
    await ensureAuthenticated();
    final encodedBrain = Uri.encodeComponent(brainId);
    final encodedApp = Uri.encodeComponent(appId);
    final res = await _http
        .get(
          baseUri.resolve('/brains/$encodedBrain/apps/$encodedApp/view'),
          headers: _authHeaders(),
        )
        .timeout(const Duration(seconds: 25));
    _captureCookies(res);
    if (res.statusCode < 200 || res.statusCode >= 300 || res.body.isEmpty) {
      throw StateError('Screen $appId returned HTTP ${res.statusCode}');
    }
    final decoded = jsonDecode(res.body);
    return decoded is Map ? Map<String, dynamic>.from(decoded) : null;
  }

  Stream<Map<String, dynamic>> watchScreenView(String appId) async* {
    await ensureAuthenticated();
    final encodedBrain = Uri.encodeComponent(brainId);
    final encodedApp = Uri.encodeComponent(appId);
    final uri = baseUri.resolve(
      '/brains/$encodedBrain/apps/$encodedApp/events',
    );
    final sse = _sse ??= SseClient(_http);
    await for (final ev in sse.connect(uri, headers: _authHeaders)) {
      if (ev.data.isEmpty) continue;
      try {
        final decoded = jsonDecode(ev.data);
        if (decoded is Map) {
          final map = Map<String, dynamic>.from(decoded);
          map['event'] = ev.event;
          yield map;
        }
      } catch (_) {}
    }
  }

  Stream<Map<String, dynamic>> watchWorkspaceEvents() async* {
    await ensureAuthenticated();
    final encodedBrain = Uri.encodeComponent(brainId);
    final uri = baseUri.resolve('/brains/$encodedBrain/workspace/events');
    final sse = _sse ??= SseClient(_http);
    await for (final ev in sse.connect(uri, headers: _authHeaders)) {
      if (ev.data.isEmpty) continue;
      try {
        final decoded = jsonDecode(ev.data);
        if (decoded is Map) {
          final map = Map<String, dynamic>.from(decoded);
          map['event'] = ev.event;
          yield map;
        }
      } catch (_) {}
    }
  }

  Stream<Map<String, dynamic>> watchChildScreenView(
    String parentAppId,
    String childPath,
  ) async* {
    await ensureAuthenticated();
    final encodedBrain = Uri.encodeComponent(brainId);
    final encodedApp = Uri.encodeComponent(parentAppId);
    final uri = baseUri.resolve(
      '/brains/$encodedBrain/apps/$encodedApp/children/$childPath/events',
    );
    final sse = _sse ??= SseClient(_http);
    await for (final ev in sse.connect(uri, headers: _authHeaders)) {
      if (ev.data.isEmpty) continue;
      try {
        final decoded = jsonDecode(ev.data);
        if (decoded is Map) {
          final map = Map<String, dynamic>.from(decoded);
          map['event'] = ev.event;
          yield map;
        }
      } catch (_) {}
    }
  }

  Future<Map<String, dynamic>?> readChildScreenView(
    String parentAppId,
    String childPath,
  ) async {
    await ensureAuthenticated();
    final encodedBrain = Uri.encodeComponent(brainId);
    final encodedApp = Uri.encodeComponent(parentAppId);
    final res = await _http
        .get(
          baseUri.resolve(
            '/brains/$encodedBrain/apps/$encodedApp/children/$childPath',
          ),
          headers: _authHeaders(),
        )
        .timeout(const Duration(seconds: 25));
    _captureCookies(res);
    if (res.statusCode < 200 || res.statusCode >= 300 || res.body.isEmpty) {
      throw StateError(
        'Child screen $parentAppId/$childPath returned HTTP ${res.statusCode}',
      );
    }
    final decoded = jsonDecode(res.body);
    return decoded is Map ? Map<String, dynamic>.from(decoded) : null;
  }

  Future<void> dispatchScreenAct({
    required String appId,
    required String target,
    required String signal,
    Object? args,
    String? value,
  }) async {
    await ensureAuthenticated();
    final encodedBrain = Uri.encodeComponent(brainId);
    final body = <String, Object?>{
      'neuron': '$brainId/apps/$appId/view',
      'target': target,
      'signal': signal,
      'args': ?args,
      'value': ?value,
    };
    final res = await _http
        .post(
          baseUri.resolve('/brains/$encodedBrain/act'),
          headers: {'content-type': 'application/json', ..._authHeaders()},
          body: jsonEncode(body),
        )
        .timeout(const Duration(seconds: 25));
    _captureCookies(res);
    if (res.statusCode < 200 || res.statusCode >= 300) {
      final detail = _extractErrorMessage(res.body);
      throw StateError(
        detail == null
            ? 'Act $signal failed with HTTP ${res.statusCode}'
            : 'Act $signal failed with HTTP ${res.statusCode}: $detail',
      );
    }
  }

  static String? _extractErrorMessage(String body) {
    if (body.isEmpty) return null;
    try {
      final decoded = jsonDecode(body);
      if (decoded is Map) {
        final msg =
            (decoded['error'] ?? decoded['message'] ?? decoded['detail'])
                ?.toString()
                .trim();
        if (msg != null && msg.isNotEmpty) return msg;
      }
    } catch (_) {}
    return null;
  }

  Future<List<int>> readLeasedFileBytes({
    required String studioId,
    required String documentPath,
  }) async {
    await ensureAuthenticated();
    final uri = baseUri
        .resolve('/api/artcraft/leased-file')
        .replace(
          queryParameters: {
            'brain': brainId,
            'studio': studioId,
            'path': documentPath,
          },
        );
    final res = await _http
        .get(uri, headers: _authHeaders())
        .timeout(const Duration(seconds: 30));
    _captureCookies(res);
    if (res.statusCode < 200 || res.statusCode >= 300) {
      throw _parseLeasedFileError(res, 'read', documentPath);
    }
    return res.bodyBytes;
  }

  Future<bool> grantFolderLease(String folderPath) async {
    try {
      await postJson('/api/artcraft/lease-folder', {
        'brain': brainId,
        'folder': folderPath,
      }, timeout: const Duration(seconds: 15));
      return true;
    } catch (_) {
      return false;
    }
  }

  LeasedFileException _parseLeasedFileError(
    http.Response res,
    String action,
    String documentPath,
  ) {
    String? folder;
    var message =
        'Leased file $action failed with HTTP ${res.statusCode} for $documentPath';
    if (res.body.isNotEmpty) {
      try {
        final decoded = jsonDecode(res.body);
        if (decoded is Map) {
          folder = decoded['folder']?.toString();
          final msg = decoded['message']?.toString();
          if (msg != null && msg.isNotEmpty) message = msg;
        }
      } catch (_) {}
    }
    return LeasedFileException(
      statusCode: res.statusCode,
      message: message,
      leaseFolder: folder,
    );
  }

  Future<Map<String, dynamic>> writeLeasedFileBytesAtomic({
    required String studioId,
    required String documentPath,
    required List<int> bytes,
    String? saveId,
    bool saveAs = false,
  }) async {
    await ensureAuthenticated();
    final uri = baseUri
        .resolve('/api/artcraft/leased-file')
        .replace(
          queryParameters: {
            'brain': brainId,
            'studio': studioId,
            'path': documentPath,
            if (saveId != null && saveId.isNotEmpty) 'saveId': saveId,
            if (saveAs) 'saveAs': 'true',
          },
        );
    final res = await _http
        .put(
          uri,
          headers: {
            'content-type': 'application/octet-stream',
            ..._authHeaders(),
          },
          body: bytes,
        )
        .timeout(const Duration(seconds: 30));
    _captureCookies(res);
    if (res.statusCode < 200 || res.statusCode >= 300) {
      throw _parseLeasedFileError(res, 'save', documentPath);
    }
    final decoded = res.body.isEmpty
        ? const <String, dynamic>{}
        : jsonDecode(res.body);
    return decoded is Map
        ? Map<String, dynamic>.from(decoded)
        : const <String, dynamic>{};
  }

  Future<
    ({
      Map<String, WindowSpec> windowSpecs,
      List<DesktopAppTile> tiles,
      bool onboardingRequired,
      String companionMascotId,
      bool companionOrbEnabled,
    })
  >
  fetchDesktopProjection() async {
    const empty = (
      windowSpecs: <String, WindowSpec>{},
      tiles: <DesktopAppTile>[],
      onboardingRequired: false,
      companionMascotId: 'ino',
      companionOrbEnabled: true,
    );
    try {
      await ensureAuthenticated();
      final encodedBrain = Uri.encodeComponent(brainId);
      final res = await _http
          .get(
            baseUri.resolve('/brains/$encodedBrain/apps/desktop/projection'),
            headers: _authHeaders(),
          )
          .timeout(const Duration(seconds: 10));
      _captureCookies(res);
      if (res.statusCode < 200 || res.statusCode >= 300 || res.body.isEmpty) {
        return empty;
      }
      final decoded = jsonDecode(res.body);
      if (decoded is! Map) return empty;
      final onboardingRequired = decoded['onboardingRequired'] == true;
      final rawMascot = decoded['companionMascotId']?.toString().trim();
      final companionMascotId = (rawMascot != null && rawMascot.isNotEmpty)
          ? rawMascot.toLowerCase()
          : 'ino';
      final companionOrbEnabled = decoded['companionOrbEnabled'] is bool
          ? decoded['companionOrbEnabled'] as bool
          : true;
      final rawTiles = decoded['tiles'];
      if (rawTiles is! List) {
        return (
          windowSpecs: const <String, WindowSpec>{},
          tiles: const <DesktopAppTile>[],
          onboardingRequired: onboardingRequired,
          companionMascotId: companionMascotId,
          companionOrbEnabled: companionOrbEnabled,
        );
      }
      final map = <String, WindowSpec>{};
      final tiles = <DesktopAppTile>[];
      for (final item in rawTiles) {
        if (item is! Map) continue;
        final id = item['id']?.toString().trim() ?? '';
        if (id.isEmpty) continue;
        final normId = ScreenWindowCatalog.normalizeAppId(id);
        final title = item['title']?.toString().trim();
        tiles.add(
          DesktopAppTile(
            id: normId,
            title: (title != null && title.isNotEmpty) ? title : normId,
            icon: item['icon']?.toString(),
            category: item['category']?.toString(),
          ),
        );
        final win = item['window'];
        if (win is Map) {
          map[normId] = WindowSpec.fromJson(Map<String, dynamic>.from(win));
        }
      }
      return (
        windowSpecs: map,
        tiles: tiles,
        onboardingRequired: onboardingRequired,
        companionMascotId: companionMascotId,
        companionOrbEnabled: companionOrbEnabled,
      );
    } catch (_) {
      return empty;
    }
  }

  Future<Map<String, WindowSpec>> fetchWindowSpecs() async =>
      (await fetchDesktopProjection()).windowSpecs;

  Future<ArtCraftStudioStatus> getArtCraftStudioStatus(String studioId) async {
    await ensureAuthenticated();
    final encoded = Uri.encodeComponent(studioId.trim().toLowerCase());
    final res = await _http
        .get(
          baseUri.resolve('/api/artcraft/$encoded/status'),
          headers: _authHeaders(),
        )
        .timeout(const Duration(seconds: 15));
    _captureCookies(res);
    if (res.statusCode < 200 || res.statusCode >= 300 || res.body.isEmpty) {
      throw StateError('Failed to query $studioId status (${res.statusCode}).');
    }
    final decoded = jsonDecode(res.body);
    return ArtCraftStudioStatus.fromJson(
      studioId,
      decoded is Map ? Map<String, dynamic>.from(decoded) : const {},
    );
  }

  Future<ArtCraftStudioStatus> installArtCraftStudio(
    String studioId, {
    bool background = true,
  }) async {
    await ensureAuthenticated();
    final encoded = Uri.encodeComponent(studioId.trim().toLowerCase());
    final uri = baseUri
        .resolve('/api/artcraft/$encoded/install')
        .replace(
          queryParameters: {'background': background ? 'true' : 'false'},
        );
    final res = await _http
        .post(uri, headers: _authHeaders())
        .timeout(
          background ? const Duration(seconds: 20) : const Duration(minutes: 5),
        );
    _captureCookies(res);
    if (res.statusCode < 200 || res.statusCode >= 300 || res.body.isEmpty) {
      final detail = _extractErrorMessage(res.body);
      throw StateError(
        detail ?? 'Failed to install $studioId (${res.statusCode}).',
      );
    }
    final decoded = jsonDecode(res.body);
    return ArtCraftStudioStatus.fromJson(
      studioId,
      decoded is Map ? Map<String, dynamic>.from(decoded) : const {},
    );
  }

  Map<String, String> wsAuthHeaders() => _authHeaders();

  Uri resolveWsUri(String pathOrUrl) {
    final r = baseUri.resolve(pathOrUrl);
    final s = r.scheme == 'https'
        ? 'wss'
        : r.scheme == 'http'
        ? 'ws'
        : r.scheme;
    return r.replace(scheme: s);
  }

  Future<Map<String, dynamic>> postJson(String path, Map<String, Object?> payload, {Duration timeout = const Duration(seconds: 20)}) =>
      _postForJson(path, 'application/json', jsonEncode(payload), timeout);

  Future<Map<String, dynamic>> postAudioWav(String path, Uint8List wavBytes, {Duration timeout = const Duration(seconds: 25)}) =>
      _postForJson(path, 'audio/wav', wavBytes, timeout);

  Future<Map<String, dynamic>> _postForJson(String path, String contentType, Object body, Duration timeout) async {
    await ensureAuthenticated();
    final res = await _http.post(baseUri.resolve(path), headers: {'content-type': contentType, ..._authHeaders()}, body: body).timeout(timeout);
    _captureCookies(res);
    if (res.statusCode < 200 || res.statusCode >= 300) {
      final detail = _extractErrorMessage(res.body);
      throw StateError(
        detail == null
            ? 'POST $path failed with HTTP ${res.statusCode}'
            : 'POST $path failed with HTTP ${res.statusCode}: $detail',
      );
    }
    if (res.body.isEmpty) return const <String, dynamic>{};
    final decoded = jsonDecode(res.body);
    return decoded is Map ? Map<String, dynamic>.from(decoded) : const {};
  }

  Future<void> dispose() async {
    await _link?.shutdown();
    if (_ownsHttp) _http.close();
  }
}
