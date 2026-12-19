import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// Canonical IDs for the compiled OS neuron apps, native OS surfaces,
/// Media Gallery, UI Kit, Blender 3D compartment, and the 16 standalone
/// ArtCraft studios (`SPEC.md §2.2`).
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
};

/// Normalizes OS app identifiers (stripping optional `app.` prefixes and
/// resolving canonical aliases such as `videocraft` -> `filmcraft`).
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

/// A single app entry returned by the server-driven `/apps/manifest` endpoint.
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

/// Server-driven app manifest (`GET /brains/{brain}/apps/manifest`), used as
/// the primary source of truth for known/allowed app IDs and capabilities.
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

/// The app keys the shell can open a window for: the brain's installed apps
/// reported by the desktop catalog and apps endpoint, merged with any
/// server-provided [manifest] entries. A view's `OpenWindow` intent for any
/// other app, except a folded or dynamic one, is refused by the intent gate.
Set<String> knownAppsFor(
  Iterable<String> installed, {
  ServerAppManifest? manifest,
}) => {
  for (final app in installed)
    if (normalizeOsAppId(app).isNotEmpty) normalizeOsAppId(app),
  if (manifest != null) ...manifest.knownIds,
};

/// Returns true when [app] is an explicit dynamic VibeOS screen identifier
/// (`screen.dynamic/<id>` or `dynamic:<id>`) that can be opened without waiting
/// for a static compile-time whitelist.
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

/// The intent gate's question: an installed app (including dynamic VibeOS apps
/// returned by the backend manifest), an explicit dynamic screen id, or one
/// folded into another app's surface ([foldedApps]) that opens by id though
/// the launcher hides it.
bool Function(String app) knowsAppIn(Set<String> known) => (app) {
  final norm = normalizeOsAppId(app);
  return known.contains(norm) ||
      isFoldedApp(norm) ||
      isDynamicScreenAppId(norm);
};

/// Resolves the canonical [IcAppIconSpec] for any compiled OS app, native
/// surface, or ArtCraft studio ID.
IcAppIconSpec iconSpecForKnownApp(String appId) =>
    IcAppIcon.resolveSpec(normalizeOsAppId(appId));

/// The 16 standalone Craft Studios.
/// Hidden from the default consumer launcher (they live inside the unified
/// Creative Studio / ArtCraft entry or are invoked on-demand by Ino).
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

/// Internal developer / QA tools hidden from the default consumer launcher
/// behind the Developer toggle.
const Set<String> developerHiddenAppIds = {
  'devui',
  'aspire',
  'engineer',
  'uikit',
  'installer',
  'muncly',
};

/// The 4 calm top-level surfaces in the IntoChat OS launcher.
const List<String> calmLauncherSurfaces = [
  'Home',
  'Spaces & Calls',
  'Workspace',
  'System',
];

/// Returns true if [appId] is a Craft Studio or internal developer tool that
/// should stay hidden from the default consumer launcher unless Developer mode
/// is enabled (or invoked on demand by Ino). When [manifest] contains [appId],
/// its server-declared `hidden` flag takes precedence over hardcoded sets.
bool isDeveloperOrOnDemandApp(String appId, {ServerAppManifest? manifest}) {
  final norm = normalizeOsAppId(appId);
  final entry = manifest?.entryFor(norm);
  if (entry != null) return entry.hidden;
  return craftStudioAppIds.contains(norm) ||
      developerHiddenAppIds.contains(norm);
}

/// Maps any OS app ID to one of the 4 calm launcher surfaces:
/// `Home`, `Spaces & Calls`, `Workspace`, or `System`.
/// When [manifest] contains [appId] with a recognized calm surface category,
/// the server-declared category takes precedence.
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
    'usage' ||
    'vault' ||
    'devui' ||
    'aspire' ||
    'installer' ||
    'uikit' => 'System',
    _ => 'Home',
  };
}

/// Canonical `ITransitions` transition token (`ViewTransition`) used when
/// launching or focusing [appId].
String transitionForKnownApp(String appId) => switch (normalizeOsAppId(appId)) {
  'settings' || 'marketplace' || 'codebase' => 'hero-morph',
  'files' || 'tasks' || 'usage' => 'shared-axis-x',
  _ => 'fade-through',
};
