import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

const Set<String> compiledOsAppIds = {
  'settings',
  'marketplace',
  'tasks',
  'usage',
  'creator',
  'engineer',
  'codebase',
  'creative-studio',
  'artcraft',
  'photocraft',
  'filmcraft',
  'vectorcraft',
  'lightcraft',
  'effectcraft',
  'designcraft',
  'pdfcraft',
  'wordcraft',
  'soundcraft',
  'deckcraft',
  'cadcraft',
  'gridcraft',
  'figcraft',
  'texturecraft',
  'materialcraft',
  'solidcraft',
  'blender',
  'data',
  'markdraw',
  'gallery',
  'uikit',
  'media',
  'devui',
  'aspire',
  'installer',
  'linear',
  'muncly',
  'ino',
  'files',
  'friends',
  'vault',
  'browser',
  'mesh',
};

String normalizeOsAppId(String app) {
  var norm = app.trim().toLowerCase();
  if (norm.startsWith('app.')) {
    norm = norm.substring('app.'.length);
  }
  if (norm == 'videocraft') return 'filmcraft';
  if (norm == 'assistant' || norm == 'ino.studio' || norm == 'ino studio') {
    return 'ino';
  }
  return norm;
}

class ServerAppManifestEntry {
  const ServerAppManifestEntry({
    required this.id,
    required this.title,
    this.kind = 'installed',
    this.category = 'Workspace',
    this.capabilities = const [],
    this.hidden = false,
  });

  final String id;
  final String title;
  final String kind;
  final String category;
  final List<String> capabilities;
  final bool hidden;

  String get normalizedId => normalizeOsAppId(id);

  bool get isDynamic =>
      kind == 'dynamic' || capabilities.contains('dynamic-screen');

  factory ServerAppManifestEntry.fromJson(Map<String, dynamic> json) {
    final rawCapabilities = json['capabilities'];
    return ServerAppManifestEntry(
      id: (json['id'] ?? '').toString(),
      title: (json['title'] ?? json['id'] ?? '').toString(),
      kind: (json['kind'] ?? 'installed').toString(),
      category: (json['category'] ?? 'Workspace').toString(),
      capabilities: rawCapabilities is List
          ? rawCapabilities.map((e) => e.toString()).toList(growable: false)
          : const [],
      hidden: json['hidden'] == true,
    );
  }
}

class ServerAppManifest {
  const ServerAppManifest({
    this.schemaVersion = 1,
    this.brainId = '',
    this.apps = const [],
  });

  final int schemaVersion;
  final String brainId;
  final List<ServerAppManifestEntry> apps;

  Set<String> get knownIds => {
    for (final app in apps)
      if (app.normalizedId.isNotEmpty) app.normalizedId,
  };

  ServerAppManifestEntry? entryFor(String appId) {
    final norm = normalizeOsAppId(appId);
    for (final app in apps) {
      if (app.normalizedId == norm) return app;
    }
    return null;
  }

  factory ServerAppManifest.fromJson(Map<String, dynamic> json) {
    final rawApps = json['apps'];
    return ServerAppManifest(
      schemaVersion: json['schemaVersion'] is int
          ? json['schemaVersion'] as int
          : 1,
      brainId: (json['brainId'] ?? '').toString(),
      apps: rawApps is List
          ? rawApps
                .whereType<Map<String, dynamic>>()
                .map(ServerAppManifestEntry.fromJson)
                .toList(growable: false)
          : const [],
    );
  }
}

Set<String> knownAppsFor(
  Iterable<String> installed, {
  ServerAppManifest? manifest,
}) => {
  for (final app in installed)
    if (normalizeOsAppId(app).isNotEmpty) normalizeOsAppId(app),
  if (manifest != null) ...manifest.knownIds,
};

bool isDynamicScreenAppId(String app) {
  final norm = normalizeOsAppId(app);
  if (norm.startsWith('screen.dynamic/')) {
    return norm.substring('screen.dynamic/'.length).trim().isNotEmpty;
  }
  if (norm.startsWith('dynamic:')) {
    return norm.substring('dynamic:'.length).trim().isNotEmpty;
  }
  return false;
}

bool Function(String app) knowsAppIn(Set<String> known) => (app) {
  final norm = normalizeOsAppId(app);
  return known.contains(norm) ||
      isFoldedApp(norm) ||
      isDynamicScreenAppId(norm);
};

IcAppIconSpec iconSpecForKnownApp(String appId) =>
    IcAppIcon.resolveSpec(normalizeOsAppId(appId));

const Set<String> craftStudioAppIds = {
  'photocraft',
  'filmcraft',
  'vectorcraft',
  'lightcraft',
  'effectcraft',
  'designcraft',
  'pdfcraft',
  'wordcraft',
  'soundcraft',
  'deckcraft',
  'cadcraft',
  'gridcraft',
  'figcraft',
  'texturecraft',
  'materialcraft',
  'solidcraft',
  'blender',
};

const Set<String> developerHiddenAppIds = {
  'devui',
  'aspire',
  'engineer',
  'uikit',
  'installer',
  'muncly',
};

const List<String> calmLauncherSurfaces = [
  'Home',
  'Spaces & Calls',
  'Workspace',
  'System',
];

bool isDeveloperOrOnDemandApp(String appId, {ServerAppManifest? manifest}) {
  final norm = normalizeOsAppId(appId);
  final entry = manifest?.entryFor(norm);
  if (entry != null) return entry.hidden;
  return craftStudioAppIds.contains(norm) ||
      developerHiddenAppIds.contains(norm);
}

String calmSurfaceForApp(String appId, {ServerAppManifest? manifest}) {
  final norm = normalizeOsAppId(appId);
  final entry = manifest?.entryFor(norm);
  if (entry != null && calmLauncherSurfaces.contains(entry.category)) {
    return entry.category;
  }
  return switch (norm) {
    'ino' || 'home' || 'chat' || 'friends' => 'Spaces & Calls',
    'files' ||
    'gallery' ||
    'media' ||
    'tasks' ||
    'codebase' ||
    'data' ||
    'markdraw' ||
    'linear' ||
    'creative-studio' ||
    'artcraft' ||
    'creator' ||
    'browser' => 'Workspace',
    'settings' ||
    'marketplace' ||
    'mesh' ||
    'usage' ||
    'vault' ||
    'devui' ||
    'aspire' ||
    'installer' ||
    'uikit' => 'System',
    _ => 'Home',
  };
}

String transitionForKnownApp(String appId) => switch (normalizeOsAppId(appId)) {
  'settings' || 'marketplace' || 'codebase' => 'hero-morph',
  'files' || 'tasks' || 'usage' => 'shared-axis-x',
  _ => 'fade-through',
};
