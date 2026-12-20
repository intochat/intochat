import 'dart:convert';
import 'dart:io';

import 'package:flutter/foundation.dart' show visibleForTesting;
import 'package:path_provider/path_provider.dart';

typedef PreferencesDirectoryProvider = Future<Directory> Function();

@visibleForTesting
PreferencesDirectoryProvider? debugOverridePreferencesDirectoryProvider;

@visibleForTesting
Directory Function()? debugOverrideLegacyTempDirectoryProvider;

@visibleForTesting
bool? debugOverrideIsMacOsOrLinux;

String _encodedFileName(String key) =>
    '${base64Url.encode(utf8.encode(key))}.json';

Future<Directory> resolvePreferencesDirectory() async {
  final provider =
      debugOverridePreferencesDirectoryProvider ??
      getApplicationSupportDirectory;
  final appSupport = await provider();
  return Directory(
    '${appSupport.path}${Platform.pathSeparator}IntoChat.OS${Platform.pathSeparator}preferences',
  );
}

File _legacyTempFile(String key) {
  final tempDir =
      (debugOverrideLegacyTempDirectoryProvider ??
      () => Directory.systemTemp)();
  return File(
    '${tempDir.path}/IntoChat.OS/preferences/${_encodedFileName(key)}',
  );
}

bool _isMacOsOrLinux() =>
    debugOverrideIsMacOsOrLinux ?? (Platform.isMacOS || Platform.isLinux);

Future<File> _primaryFile(String key) async {
  final dir = await resolvePreferencesDirectory();
  return File('${dir.path}${Platform.pathSeparator}${_encodedFileName(key)}');
}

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

Future<void> writePreferences(String key, String value) async {
  final file = await _primaryFile(key);
  await file.parent.create(recursive: true);
  await file.writeAsString(value, flush: true);
}
