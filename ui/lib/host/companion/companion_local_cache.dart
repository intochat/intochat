import 'dart:convert';
import 'dart:io';

import 'package:flutter/foundation.dart';

/// Local-first persistence projection for Companion Mascot preferences
/// (instant boot before Kernel connects; survives app rebuilds & restarts).
final class CompanionLocalConfig {
  const CompanionLocalConfig({required this.enabled, required this.mascotId});

  final bool enabled;
  final String mascotId;

  Map<String, Object?> toJson() => <String, Object?>{
    'enabled': enabled,
    'mascotId': mascotId,
  };

  static CompanionLocalConfig? fromJson(Object? raw) {
    if (raw is! Map) return null;
    final enabled = raw['enabled'];
    final mascotId = raw['mascotId'];
    if (enabled is! bool || mascotId is! String || mascotId.trim().isEmpty) {
      return null;
    }
    return CompanionLocalConfig(enabled: enabled, mascotId: mascotId.trim());
  }
}

final class CompanionLocalCache {
  const CompanionLocalCache();

  File? _resolveFile() {
    if (kIsWeb) return null;
    final base = Platform.isWindows
        ? (Platform.environment['LOCALAPPDATA'] ??
              Platform.environment['USERPROFILE'])
        : (Platform.environment['XDG_CONFIG_HOME'] ??
              Platform.environment['HOME']);
    if (base == null || base.trim().isEmpty) return null;
    return File(
      '$base${Platform.pathSeparator}IntoChat${Platform.pathSeparator}companion_config.json',
    );
  }

  Future<CompanionLocalConfig?> read() async {
    try {
      final file = _resolveFile();
      if (file == null || !await file.exists()) return null;
      final decoded = jsonDecode(await file.readAsString());
      return CompanionLocalConfig.fromJson(decoded);
    } catch (_) {
      return null;
    }
  }

  Future<void> write(CompanionLocalConfig config) async {
    try {
      final file = _resolveFile();
      if (file == null) return;
      await file.parent.create(recursive: true);
      await file.writeAsString(jsonEncode(config.toJson()));
    } catch (_) {
      // Best-effort local cache; never block UI on filesystem errors.
    }
  }
}
