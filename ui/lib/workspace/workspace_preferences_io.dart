import 'dart:convert';
import 'dart:io';

import 'package:flutter/foundation.dart' show visibleForTesting;
import 'package:path_provider/path_provider.dart';

typedef PreferencesDirectoryProvider = Future<Directory> Function();

/// Test hook to override `getApplicationSupportDirectory()`.
@visibleForTesting
PreferencesDirectoryProvider? debugOverridePreferencesDirectoryProvider;

/// Test hook to override the legacy `Directory.systemTemp` root used for one-time migration.
@visibleForTesting
Directory Function()? debugOverrideLegacyTempDirectoryProvider;

/// Test hook to override macOS/Linux detection during migration tests.
@visibleForTesting
bool? debugOverrideIsMacOsOrLinux;

String _encodedFileName(String key) => '${base64Url.encode(utf8.encode(key))}.json';

Future<Directory> resolvePreferencesDirectory() async {
  final provider =
      debugOverridePreferencesDirectoryProvider ?? getApplicationSupportDirectory;
  final appSupport = await provider();
  return Directory('${appSupport.path}${Platform.pathSeparator}IntoChat.OS${Platform.pathSeparator}preferences');
}

File _legacyTempFile(String key) {
  final tempDir =
      (debugOverrideLegacyTempDirectoryProvider ?? () => Directory.systemTemp)();
  return File('${tempDir.path}/IntoChat.OS/preferences/${_encodedFileName(key)}');
}

bool _isMacOsOrLinux() =>
    debugOverrideIsMacOsOrLinux ?? (Platform.isMacOS || Platform.isLinux);

Future<File> _primaryFile(String key) async {
  final dir = await resolvePreferencesDirectory();
  return File('${dir.path}${Platform.pathSeparator}${_encodedFileName(key)}');
}

/// Reads a preference JSON payload from `getApplicationSupportDirectory()`.
/// On macOS/Linux, performs a one-time non-destructive migration from the legacy
/// `Directory.systemTemp` location if the primary file does not yet exist.
Future<String?> readPreferences(String key) async {
  final file = await _primaryFile(key);
  if (await file.exists()) {
    return file.readAsString();
  }

  if (_isMacOsOrLinux()) {
    final legacy = _legacyTempFile(key);
    if (await legacy.exists()) {
      final contents = await legacy.readAsString();
      await file.parent.create(recursive: true);
      await file.writeAsString(contents, flush: true);
      return contents;
    }
  }

  return null;
}

/// Writes a preference JSON payload strictly to `getApplicationSupportDirectory()`.
/// Never falls back to `Directory.systemTemp`.
Future<void> writePreferences(String key, String value) async {
  final file = await _primaryFile(key);
  await file.parent.create(recursive: true);
  await file.writeAsString(value, flush: true);
}
