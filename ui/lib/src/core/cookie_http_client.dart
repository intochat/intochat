import 'package:http/http.dart' as http;

import 'basic_credentials.dart';

final class CookieHttpClient extends http.BaseClient {
  CookieHttpClient(this._inner, {this.credentials, this.presenceToken});

  final http.Client _inner;
  final Map<String, String> _cookies = {};

  final BasicCredentials? credentials;

  final String? presenceToken;

  Map<String, String> get cookies => Map.unmodifiable(_cookies);

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    final credential = credentials;
    if (credential != null && !request.headers.containsKey('authorization')) {
      request.headers['authorization'] = credential.authorizationHeader;
    }

    final presence = presenceToken;
    if (presence != null &&
        presence.isNotEmpty &&
        !request.headers.keys.any(
          (k) => k.toLowerCase() == 'x-intochat-presence',
        )) {
      request.headers['X-IntoChat-Presence'] = presence;
    }

    if (_cookies.isNotEmpty && !request.headers.containsKey('cookie')) {
      request.headers['cookie'] = _cookies.entries
          .map((entry) => '${entry.key}=${entry.value}')
          .join('; ');
    }

    final response = await _inner.send(request);
    _captureCookies(response.headers);
    return response;
  }

  void _captureCookies(Map<String, String> headers) {
    final raw = headers['set-cookie'];
    if (raw == null || raw.isEmpty) {
      return;
    }

    for (final part in _splitSetCookie(raw)) {
      final pair = part.split(';').first.trim();
      final eq = pair.indexOf('=');
      if (eq <= 0) {
        continue;
      }
      final name = pair.substring(0, eq).trim();
      final value = pair.substring(eq + 1).trim();
      if (name.isEmpty) {
        continue;
      }
      _cookies[name] = value;
    }
  }

  static Iterable<String> _splitSetCookie(String raw) {
    final result = <String>[];
    var start = 0;
    var i = 0;
    while (i < raw.length) {
      if (raw[i] == ',') {
        final slice = raw.substring(start, i);
        if (RegExp(
          r'expires\s*=\s*\w+$',
          caseSensitive: false,
        ).hasMatch(slice.trimRight())) {
          i++;
          continue;
        }
        result.add(slice.trim());
        start = i + 1;
      }
      i++;
    }
    final tail = raw.substring(start).trim();
    if (tail.isNotEmpty) {
      result.add(tail);
    }
    return result;
  }

  @override
  void close() => _inner.close();
}
