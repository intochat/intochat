import 'dart:async';

import 'package:shared_preferences/shared_preferences.dart';

const _uiBaseStorageKey = 'intochat.os.uiBase';

String? _cachedUiBase;

Future<void> hydrateStoredUiBase() async {
  try {
    final prefs = await SharedPreferences.getInstance();
    final saved = prefs.getString(_uiBaseStorageKey)?.trim();
    if (saved != null && saved.isNotEmpty) {
      _cachedUiBase = saved;
    }
  } catch (_) {}
}

Uri? sameOriginUiBase() => null;

String? queryUiBase() => null;

String? storedUiBase() => _cachedUiBase;

void storeUiBase(String value) {
  final trimmed = value.trim();
  _cachedUiBase = trimmed.isEmpty ? null : trimmed;
  unawaited(_persistUiBase(trimmed));
}

void clearStoredUiBase() {
  _cachedUiBase = null;
  unawaited(_persistUiBase(''));
}

Future<void> _persistUiBase(String value) async {
  try {
    final prefs = await SharedPreferences.getInstance();
    if (value.isEmpty) {
      await prefs.remove(_uiBaseStorageKey);
    } else {
      await prefs.setString(_uiBaseStorageKey, value);
    }
  } catch (_) {}
}

String? consumeWebPresenceToken() => null;
