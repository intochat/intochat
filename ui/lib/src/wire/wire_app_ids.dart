/// Pure built-in OS app identifier and alias table shared by wire view-path
/// inference and `IcAppIcon` visual spec resolution.
library;

const Set<String> kBuiltInWireAppIds = {
  'ino',
  'aspire',
  'muncly',
  'brain',
  'workspace',
  'desktop',
  'usage',
  'files',
  'creator',
  'gallery',
  'uikit',
  'media',
  'blender',
  'tasks',
  'trace',
  'friends',
  'post',
  'settings',
  'data',
  'datavisualizer',
  'markdraw',
  'photocraft',
  'filmcraft',
  'artcraft',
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
};

const Map<String, String> kWireAppIdAliases = {
  'assistant': 'ino',
  'ino studio': 'ino',
  'ino.studio': 'ino',
  'brain graph': 'brain',
  'home': 'desktop',
  'token usage': 'usage',
  'file': 'files',
  'file vault': 'files',
  'task': 'tasks',
  'trace': 'trace',
  'system traces': 'trace',
  'excalidraw': 'markdraw',
  'videocraft': 'filmcraft',
  'studio': 'creator',
  'ui gallery': 'gallery',
  'ui kit': 'uikit',
  'widgetbook': 'gallery',
  'media gallery': 'media',
  'friend': 'friends',
  'publish': 'post',
  'setting': 'settings',
  'data visualizer': 'datavisualizer',
  'data studio': 'data',
};

String normalizeWireAppId(String raw) {
  final lower = raw.trim().toLowerCase();
  if (kBuiltInWireAppIds.contains(lower)) return lower;
  final aliased = kWireAppIdAliases[lower];
  if (aliased != null) return aliased;
  if (lower.startsWith('artcraft:')) {
    final candidate = lower.substring('artcraft:'.length);
    if (kBuiltInWireAppIds.contains(candidate)) return candidate;
  }
  return lower;
}

bool isKnownWireAppId(String rawAppId) =>
    kBuiltInWireAppIds.contains(normalizeWireAppId(rawAppId));

String inferAppIdFromViewPath(String view) {
  final trimmed = view.trim().toLowerCase();
  final appsIdx = trimmed.indexOf('/apps/');
  final String? rest = appsIdx >= 0
      ? trimmed.substring(appsIdx + 6)
      : trimmed.startsWith('apps/')
      ? trimmed.substring(5)
      : null;
  if (rest != null) {
    final slash = rest.indexOf('/');
    final seg = (slash >= 0 ? rest.substring(0, slash) : rest).trim();
    if (seg.isNotEmpty) {
      final norm = normalizeWireAppId(seg);
      if (isKnownWireAppId(norm)) return norm;
    }
  }
  return 'ino';
}
