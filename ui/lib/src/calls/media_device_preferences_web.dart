import 'dart:convert';

import 'package:web/web.dart' as web;

import 'media_device_preferences.dart';

MediaDevicePreferencesStore createPlatformMediaDevicePreferencesStore() =>
    _WebMediaDevicePreferencesStore();

class _WebMediaDevicePreferencesStore implements MediaDevicePreferencesStore {
  static const String _storageKey = 'intochat.media_device_preferences.v1';

  @override
  Future<MediaDevicePreferences> load() async {
    try {
      final raw = web.window.localStorage.getItem(_storageKey);
      if (raw == null || raw.isEmpty) {
        return const MediaDevicePreferences();
      }
      final decoded = jsonDecode(raw);
      if (decoded is Map<String, dynamic>) {
        return MediaDevicePreferences.fromJson(decoded.cast<String, Object?>());
      }
    } catch (_) {
      // Ignore corrupt/unreadable localStorage entries.
    }
    return const MediaDevicePreferences();
  }

  @override
  Future<void> save(MediaDevicePreferences preferences) async {
    try {
      web.window.localStorage.setItem(
        _storageKey,
        jsonEncode(preferences.toJson()),
      );
    } catch (_) {
      // Best-effort local persistence.
    }
  }
}
