import 'package:flutter/foundation.dart';

enum WindowRole { workspace, inspector, utility, studio, sheet }

enum WindowPlacement { auto, centerMonitor, centerParent, cascade }

@immutable
final class WindowSpec {
  const WindowSpec({
    required this.role,
    required this.width,
    required this.height,
    required this.minWidth,
    required this.minHeight,
    required this.placement,
  });

  final WindowRole role;
  final int width;
  final int height;
  final int minWidth;
  final int minHeight;
  final WindowPlacement placement;

  static WindowSpec defaultsForRole(WindowRole role) => switch (role) {
    WindowRole.sheet => const WindowSpec(
      role: WindowRole.sheet,
      width: 480,
      height: 440,
      minWidth: 400,
      minHeight: 360,
      placement: WindowPlacement.centerParent,
    ),
    WindowRole.utility => const WindowSpec(
      role: WindowRole.utility,
      width: 380,
      height: 540,
      minWidth: 340,
      minHeight: 460,
      placement: WindowPlacement.centerParent,
    ),
    WindowRole.inspector => const WindowSpec(
      role: WindowRole.inspector,
      width: 940,
      height: 660,
      minWidth: 720,
      minHeight: 520,
      placement: WindowPlacement.centerParent,
    ),
    WindowRole.studio => const WindowSpec(
      role: WindowRole.studio,
      width: 1240,
      height: 780,
      minWidth: 860,
      minHeight: 560,
      placement: WindowPlacement.centerMonitor,
    ),
    WindowRole.workspace => const WindowSpec(
      role: WindowRole.workspace,
      width: 1080,
      height: 720,
      minWidth: 680,
      minHeight: 500,
      placement: WindowPlacement.cascade,
    ),
  };

  static WindowSpec fromJson(Map<String, dynamic>? json) {
    if (json == null) return defaultsForRole(WindowRole.workspace);
    final role = _parseRole(json['role']);
    final base = defaultsForRole(role);
    final w = _positiveInt(json['width']) ?? base.width;
    final h = _positiveInt(json['height']) ?? base.height;
    final minW = _positiveInt(json['minWidth']) ?? base.minWidth;
    final minH = _positiveInt(json['minHeight']) ?? base.minHeight;
    final parsedPlace = _parsePlacement(json['placement']);
    return WindowSpec(
      role: role,
      width: w < minW ? minW : w,
      height: h < minH ? minH : h,
      minWidth: minW,
      minHeight: minH,
      placement: parsedPlace == WindowPlacement.auto
          ? base.placement
          : parsedPlace,
    );
  }

  String get wirePlacement => switch (placement) {
    WindowPlacement.centerParent => 'centerParent',
    WindowPlacement.cascade => 'cascade',
    WindowPlacement.centerMonitor || WindowPlacement.auto => 'centerMonitor',
  };

  Map<String, Object> toHostArgs() => <String, Object>{
    'width': width,
    'height': height,
    'minWidth': minWidth,
    'minHeight': minHeight,
    'placement': wirePlacement,
  };

  static WindowRole _parseRole(Object? raw) {
    final s = raw?.toString().trim().toLowerCase() ?? '';
    return switch (s) {
      'sheet' => WindowRole.sheet,
      'utility' => WindowRole.utility,
      'inspector' => WindowRole.inspector,
      'studio' => WindowRole.studio,
      _ => WindowRole.workspace,
    };
  }

  static WindowPlacement _parsePlacement(Object? raw) {
    final s = raw?.toString().trim().toLowerCase() ?? '';
    return switch (s) {
      'centerparent' => WindowPlacement.centerParent,
      'centermonitor' => WindowPlacement.centerMonitor,
      'cascade' => WindowPlacement.cascade,
      _ => WindowPlacement.auto,
    };
  }

  static int? _positiveInt(Object? raw) {
    if (raw is int && raw > 0) return raw;
    if (raw is num && raw > 0) return raw.round();
    if (raw is String) {
      final parsed = int.tryParse(raw.trim());
      if (parsed != null && parsed > 0) return parsed;
    }
    return null;
  }
}

final class ScreenWindowCatalog {
  final Map<String, WindowSpec> _specs = <String, WindowSpec>{};

  static String normalizeAppId(String raw) {
    final lower = raw.trim().toLowerCase();
    return lower.startsWith('app.') ? lower.substring(4) : lower;
  }

  void updateAll(Map<String, WindowSpec> incoming) {
    for (final entry in incoming.entries) {
      _specs[normalizeAppId(entry.key)] = entry.value;
    }
  }

  WindowSpec resolve(
    String appId, {
    bool secure = false,
    bool isStudio = false,
    WindowRole? fallbackRole,
  }) {
    final key = normalizeAppId(appId);
    final declared = _specs[key];
    if (declared != null) return declared;
    if (secure) return WindowSpec.defaultsForRole(WindowRole.sheet);
    if (isStudio) return WindowSpec.defaultsForRole(WindowRole.studio);
    if (fallbackRole != null) return WindowSpec.defaultsForRole(fallbackRole);
    return WindowSpec.defaultsForRole(WindowRole.workspace);
  }
}
