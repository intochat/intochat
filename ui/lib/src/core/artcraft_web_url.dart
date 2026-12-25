String resolveHttpOrigin(
  Uri? uri, {
  String fallback = 'http://127.0.0.1:5000',
}) {
  if (uri != null &&
      (uri.scheme == 'http' || uri.scheme == 'https') &&
      uri.host.isNotEmpty) {
    return uri.origin;
  }
  return fallback;
}

const Map<String, int> artCraftDefaultWebPorts = {
  'photocraft': 18082,
  'filmcraft': 18083,
  'vectorcraft': 18084,
  'lightcraft': 18085,
  'effectcraft': 18086,
  'designcraft': 18087,
  'pdfcraft': 18088,
  'wordcraft': 18089,
  'soundcraft': 18090,
  'deckcraft': 18091,
  'cadcraft': 18092,
  'gridcraft': 18093,
  'figcraft': 18094,
  'texturecraft': 18095,
  'materialcraft': 18096,
  'solidcraft': 18097,
  'sculta': 18099,
  'artcraft': 18080,
};

bool isArtCraftApp(String? rawAppId) {
  if (rawAppId == null || rawAppId.trim().isEmpty) return false;
  var norm = rawAppId.trim().toLowerCase();
  if (norm.startsWith('artcraft:')) {
    norm = norm.substring('artcraft:'.length);
  } else if (norm.startsWith('artcraft/')) {
    norm = norm.substring('artcraft/'.length);
  }
  if (norm == 'videocraft') norm = 'filmcraft';
  return artCraftDefaultWebPorts.containsKey(norm);
}

String? findArtCraftByUrlOrName(String? raw) {
  if (raw == null || raw.trim().isEmpty) return null;
  final lower = raw.toLowerCase();
  if (lower.contains('18110')) return 'photocraft';
  if (lower.contains('18111') || lower.contains('videocraft')) {
    return 'filmcraft';
  }
  for (final entry in artCraftDefaultWebPorts.entries) {
    if (lower.contains(entry.key) || lower.contains('${entry.value}')) {
      return entry.key;
    }
  }
  return null;
}

String resolveArtCraftWebUrl(
  String rawUrl, {
  String? hint,
  required bool isWeb,
  Uri? baseUri,
  String? uiBaseOrigin,
}) {
  final trimmed = rawUrl.trim();
  if (!isWeb) return trimmed;
  final base = baseUri ?? Uri.base;
  var origin = resolveHttpOrigin(base, fallback: '');
  if (origin.isEmpty) return trimmed;

  final craftId = findArtCraftByUrlOrName('${hint ?? ''} $trimmed');
  if (craftId == null) return trimmed;

  final isLocalOrEmpty =
      trimmed.isEmpty ||
      trimmed.startsWith('/artcraft/') ||
      trimmed.contains('localhost') ||
      trimmed.contains('127.0.0.1');
  if (!isLocalOrEmpty) return trimmed;

  if (uiBaseOrigin != null && uiBaseOrigin.isNotEmpty) {
    final uiOrigin = resolveHttpOrigin(
      Uri.tryParse(uiBaseOrigin),
      fallback: '',
    );
    if (uiOrigin.isNotEmpty) {
      origin = uiOrigin;
    }
  }
  final parsedRaw = Uri.tryParse(trimmed);
  final docQuery = parsedRaw?.queryParameters['doc'];
  if (docQuery != null && docQuery.isNotEmpty) {
    return '$origin/artcraft/$craftId/index.html?doc=${Uri.encodeQueryComponent(docQuery)}';
  }
  return '$origin/artcraft/$craftId/index.html';
}
