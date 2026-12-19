import 'dart:convert';
import 'dart:io';

import 'package:path_provider/path_provider.dart';

import '../core/host_environment.dart';
import 'media_device_preferences.dart';

MediaDevicePreferencesStore createPlatformMediaDevicePreferencesStore() =>
    _IoMediaDevicePreferencesStore();

class _IoMediaDevicePreferencesStore implements MediaDevicePreferencesStore {
  static const String _fileName = 'media_device_preferences.json';

  Future<File?> _resolveFile() async {
    try {
      if (IntoChatOSHostEnv.isSovereignBareMetal()) {
        final dir = Directory(IntoChatOSHostEnv.resolveSovereignConfigDir());
        return File('${dir.path}${Platform.pathSeparator}$_fileName');
      }
      final dir = await getApplicationSupportDirectory();
      return File('${dir.path}${Platform.pathSeparator}$_fileName');
    } catch (_) {
      return null;
    }
  }

  @override
  Future<MediaDevicePreferences> load() async {
    try {
      final file = await _resolveFile();
      if (file == null || !await file.exists()) {
        return const MediaDevicePreferences();
      }
      final raw = await file.readAsString();
      final decoded = jsonDecode(raw);
      if (decoded is Map<String, dynamic>) {
        return MediaDevicePreferences.fromJson(decoded.cast<String, Object?>());
      }
    } catch (_) {
      // Ignore corrupt/unreadable local preferences and fall back to defaults.
    }
    return const MediaDevicePreferences();
  }

  @override
  Future<void> save(MediaDevicePreferences preferences) async {
    try {
      final file = await _resolveFile();
      if (file == null) return;
      await file.parent.create(recursive: true);
      await file.writeAsString(jsonEncode(preferences.toJson()));
    } catch (_) {
      // Best-effort local persistence; never block call device switching.
    }
  }
}
