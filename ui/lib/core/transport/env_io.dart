import 'dart:io';

Map<String, String> readProcessEnvironment() => Platform.environment;

String? readLocalPresenceTokenFile({Map<String, String>? processEnv}) {
  final env = processEnv ?? Platform.environment;
  final candidates = <String>[];
  final explicit = env['IntoChatOS__Security__PresenceTokenFile']?.trim();
  if (explicit != null && explicit.isNotEmpty) {
    candidates.add(explicit);
  }
  final homeOverride = env['IntoChatOS__Home']?.trim();
  if (homeOverride != null && homeOverride.isNotEmpty) {
    candidates.add(
      '$homeOverride${Platform.pathSeparator}run${Platform.pathSeparator}presence',
    );
  }
  final userProfile = (env['USERPROFILE'] ?? env['HOME'])?.trim();
  if (userProfile != null && userProfile.isNotEmpty) {
    candidates.add(
      '$userProfile${Platform.pathSeparator}.intochat${Platform.pathSeparator}run${Platform.pathSeparator}presence',
    );
  }
  for (final path in candidates) {
    try {
      final file = File(path);
      if (file.existsSync()) {
        final text = file.readAsStringSync().trim();
        if (text.isNotEmpty) return text;
      }
    } catch (_) {}
  }
  return null;
}

Future<void> writeRawFrameAtomic(String path, List<int> bytes) async {
  try {
    final target = File(path);
    await target.parent.create(recursive: true);
    final tmp = File('$path.tmp');
    await tmp.writeAsBytes(bytes, flush: true);
    if (target.existsSync()) {
      await target.delete();
    }
    await tmp.rename(path);
  } catch (_) {
    try {
      await File(path).writeAsBytes(bytes, flush: true);
    } catch (_) {}
  }
}
