import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:http/http.dart' as http;

import 'package:intochat_os_flutter_shell/runtime/transport/neuron_channel.dart';
import 'package:intochat_os_flutter_shell/runtime/window/window_spec.dart';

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
      throw StateError('Act $signal failed with HTTP ${res.statusCode}');
    }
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
    await ensureAuthenticated();
    final res = await _http
        .post(
          baseUri.resolve('/api/artcraft/lease-folder'),
          headers: {'content-type': 'application/json', ..._authHeaders()},
          body: jsonEncode({'brain': brainId, 'folder': folderPath}),
        )
        .timeout(const Duration(seconds: 15));
    _captureCookies(res);
    return res.statusCode >= 200 && res.statusCode < 300;
  }

  LeasedFileException _parseLeasedFileError(
    http.Response res,
    String action,
    String documentPath,
  ) {
    String? folder;
    String message =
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

  Future<Map<String, WindowSpec>> fetchWindowSpecs() async {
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
        return const <String, WindowSpec>{};
      }
      final decoded = jsonDecode(res.body);
      if (decoded is! Map) return const <String, WindowSpec>{};
      final tiles = decoded['tiles'];
      if (tiles is! List) return const <String, WindowSpec>{};
      final map = <String, WindowSpec>{};
      for (final item in tiles) {
        if (item is! Map) continue;
        final id = item['id']?.toString().trim() ?? '';
        final win = item['window'];
        if (id.isNotEmpty && win is Map) {
          map[ScreenWindowCatalog.normalizeAppId(id)] = WindowSpec.fromJson(
            Map<String, dynamic>.from(win),
          );
        }
      }
      return map;
    } catch (_) {
      return const <String, WindowSpec>{};
    }
  }

  Future<({String text, String? error})> transcribeWavBase64(
    String wavBase64,
  ) async {
    try {
      await ensureAuthenticated();
      final res = await _http
          .post(
            baseUri.resolve('/ai/transcribe'),
            headers: {'content-type': 'application/json', ..._authHeaders()},
            body: jsonEncode({'wavBase64': wavBase64}),
          )
          .timeout(const Duration(seconds: 25));
      _captureCookies(res);
      if (res.body.isEmpty) {
        return (
          text: '',
          error: 'Empty transcription response (HTTP ${res.statusCode}).',
        );
      }
      final decoded = jsonDecode(res.body);
      if (decoded is Map) {
        return (
          text: (decoded['text'] ?? '').toString().trim(),
          error: decoded['error']?.toString(),
        );
      }
      return (text: '', error: 'Unexpected transcription payload.');
    } catch (e) {
      return (text: '', error: e.toString());
    }
  }

  Future<Map<String, dynamic>?> fetchActivitySnapshot() async {
    try {
      await ensureAuthenticated();
      final encodedBrain = Uri.encodeComponent(brainId);
      final res = await _http
          .get(
            baseUri.resolve('/brains/$encodedBrain/activity/snapshot'),
            headers: _authHeaders(),
          )
          .timeout(const Duration(seconds: 10));
      if (res.statusCode < 200 || res.statusCode >= 300 || res.body.isEmpty) {
        return null;
      }
      final decoded = jsonDecode(res.body);
      return decoded is Map ? Map<String, dynamic>.from(decoded) : null;
    } catch (_) {
      return null;
    }
  }

  Future<void> postOrchestrationCancel(String runId) =>
      _postBrainJson('/orchestrations/${Uri.encodeComponent(runId)}/cancel');

  Future<void> markAllNotificationsRead() =>
      _postBrainJson('/notifications/read-all');

  Future<void> _postBrainJson(String suffix) async {
    try {
      await ensureAuthenticated();
      await _http
          .post(
            baseUri.resolve('/brains/${Uri.encodeComponent(brainId)}$suffix'),
            headers: {'content-type': 'application/json', ..._authHeaders()},
            body: '{}',
          )
          .timeout(const Duration(seconds: 10));
    } catch (_) {}
  }

  Future<List<Map<String, dynamic>>> listModelTransfers() async {
    try {
      await ensureAuthenticated();
      final encodedBrain = Uri.encodeComponent(brainId);
      final res = await _http
          .get(
            baseUri.resolve('/brains/$encodedBrain/ai/provisioner/transfers'),
            headers: _authHeaders(),
          )
          .timeout(const Duration(seconds: 10));
      if (res.statusCode < 200 || res.statusCode >= 300 || res.body.isEmpty) {
        return const [];
      }
      final decoded = jsonDecode(res.body);
      if (decoded is List) {
        return [
          for (final item in decoded)
            if (item is Map) Map<String, dynamic>.from(item),
        ];
      }
      return const [];
    } catch (_) {
      return const [];
    }
  }

  Future<void> postProvisionerAction(String action, {String? modelId}) async {
    try {
      await ensureAuthenticated();
      final encodedBrain = Uri.encodeComponent(brainId);
      await _http
          .post(
            baseUri.resolve('/brains/$encodedBrain/ai/provisioner/$action'),
            headers: {'content-type': 'application/json', ..._authHeaders()},
            body: modelId != null ? jsonEncode({'model': modelId}) : '{}',
          )
          .timeout(const Duration(seconds: 10));
    } catch (_) {}
  }

  Future<List<Map<String, dynamic>>> listUnreadAiNotifications() async {
    try {
      await ensureAuthenticated();
      final encodedBrain = Uri.encodeComponent(brainId);
      final res = await _http
          .get(
            baseUri.resolve(
              '/brains/$encodedBrain/notifications?limit=10&unreadOnly=true',
            ),
            headers: _authHeaders(),
          )
          .timeout(const Duration(seconds: 10));
      if (res.statusCode < 200 || res.statusCode >= 300 || res.body.isEmpty) {
        return const [];
      }
      final decoded = jsonDecode(res.body);
      final items = decoded is Map ? decoded['items'] : null;
      if (items is List) {
        return [
          for (final item in items)
            if (item is Map &&
                (item['category']?.toString() ?? '') == 'ai.models')
              Map<String, dynamic>.from(item),
        ];
      }
      return const [];
    } catch (_) {
      return const [];
    }
  }

  Future<void> markNotificationRead(String id) async {
    try {
      await ensureAuthenticated();
      final encodedBrain = Uri.encodeComponent(brainId);
      final encodedId = Uri.encodeComponent(id);
      await _http
          .post(
            baseUri.resolve(
              '/brains/$encodedBrain/notifications/$encodedId/read',
            ),
            headers: _authHeaders(),
          )
          .timeout(const Duration(seconds: 10));
    } catch (_) {}
  }

  Future<void> dispose() async {
    await _link?.shutdown();
    if (_ownsHttp) _http.close();
  }
}
