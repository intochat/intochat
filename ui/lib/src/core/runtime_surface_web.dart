import 'dart:js_interop';

import 'package:web/web.dart' as web;

import 'presence_fragment.dart';

Uri? sameOriginUiBase() {
  final origin = Uri.base.origin;
  if (origin.isEmpty) {
    return null;
  }
  return Uri.parse('$origin/');
}

String? queryUiBase() {
  final value = Uri.base.queryParameters['uiBase'];
  return value == null || value.isEmpty ? null : value;
}

const _storageKey = 'intochat.os.uiBase';

Future<void> hydrateStoredUiBase() async {}

@JS('localStorage.getItem')
external JSString? _getItem(JSString key);

@JS('localStorage.setItem')
external void _setItem(JSString key, JSString value);

@JS('localStorage.removeItem')
external void _removeItem(JSString key);

String? storedUiBase() {
  try {
    return _getItem(_storageKey.toJS)?.toDart;
  } catch (_) {
    return null;
  }
}

void storeUiBase(String value) {
  try {
    if (value.trim().isEmpty) {
      _removeItem(_storageKey.toJS);
    } else {
      _setItem(_storageKey.toJS, value.trim().toJS);
    }
  } catch (_) {}
}

void clearStoredUiBase() {
  try {
    _removeItem(_storageKey.toJS);
  } catch (_) {}
}

String? _consumedWebPresenceToken;
bool _inspectedWebPresenceHash = false;

String? consumeWebPresenceToken() {
  if (_inspectedWebPresenceHash) {
    final token = _consumedWebPresenceToken;
    _consumedWebPresenceToken = null;
    return token;
  }
  _inspectedWebPresenceHash = true;
  try {
    final rawHash = web.window.location.hash;
    final parsed = parsePresenceFragment(rawHash);
    if (parsed == null) return null;
    final pathname = web.window.location.pathname;
    final search = web.window.location.search;
    final cleanUrl = '$pathname$search${parsed.remainingHash}';
    web.window.history.replaceState(null, '', cleanUrl);
    return parsed.token;
  } catch (_) {
    return null;
  }
}
