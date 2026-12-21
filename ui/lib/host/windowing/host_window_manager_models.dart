part of 'host_window_manager.dart';

const MethodChannel kHostShellChannel = MethodChannel('intochat.os/host_shell');

const Set<String> _builtInSplitStudios = {
  'gridcraft',
  'wordcraft',
  'pdfcraft',
  'soundcraft',
  'deckcraft',
  'cadcraft',
  'vectorcraft',
  'lightcraft',
  'effectcraft',
  'designcraft',
  'texturecraft',
  'materialcraft',
  'solidcraft',
  'creative-studio',
  'markdraw',
};

const Map<String, String> _knownHumanTitles = {
  'ino': 'Chat',
  'chat': 'Chat',
  'friends': 'People & Friends',
  'figcraft': 'FigCraft',
  'filmcraft': 'FilmCraft',
  'photocraft': 'PhotoCraft',
  'artcraft': 'ArtCraft',
  'gridcraft': 'GridCraft',
  'wordcraft': 'WordCraft',
  'pdfcraft': 'PdfCraft',
  'soundcraft': 'SoundCraft',
  'deckcraft': 'DeckCraft',
  'cadcraft': 'CADCraft',
  'vectorcraft': 'VectorCraft',
  'lightcraft': 'LightCraft',
  'effectcraft': 'EffectCraft',
  'designcraft': 'DesignCraft',
  'texturecraft': 'TextureCraft',
  'materialcraft': 'MaterialCraft',
  'solidcraft': 'SolidCraft',
  'blender': 'Blender',
  'codebase': 'Codebase',
  'files': 'Files',
  'media': 'Media Gallery',
  'settings': 'Settings',
  'marketplace': 'Marketplace',
  'vault': 'Secret Vault',
  'creator': 'Skill & Pack Builder',
  'notes': 'Notes & Recorder',
  'rec': 'Notes & Recorder',
  'browser': 'Browser',
  'swarm': 'Swarm',
};

@immutable
class HostWindowSpec {
  const HostWindowSpec({
    required this.windowId,
    required this.appId,
    required this.title,
    required this.viewportUri,
    this.isSplitPane = false,
    this.activeDocument,
  });

  final String windowId;
  final String appId;
  final String title;
  final String viewportUri;
  final bool isSplitPane;
  final String? activeDocument;
}

@immutable
class ParsedWindowOpenIntent {
  const ParsedWindowOpenIntent({
    required this.appId,
    required this.viewportUri,
    this.doc,
  });

  final String appId;
  final String viewportUri;
  final String? doc;

  static ParsedWindowOpenIntent? tryParse(
    String rawUri, {
    required String brainId,
  }) {
    final uri = Uri.tryParse(rawUri.trim());
    if (uri == null ||
        uri.scheme.toLowerCase() != 'os' ||
        uri.host.toLowerCase() != 'window' ||
        uri.path != '/open') {
      return null;
    }
    final rawApp = uri.queryParameters['app']?.trim() ?? '';
    if (rawApp.isEmpty) return null;
    final norm = HostWindowManager.normalizeAppId(rawApp);
    final doc = _firstNonEmpty(
      uri.queryParameters['doc'],
      uri.queryParameters['input'],
    );
    final baseViewport = AppSurfaceFactory.defaultViewportUriFor(
      norm,
      brainId: brainId,
    );
    final viewport = doc == null
        ? baseViewport
        : '$baseViewport?doc=${Uri.encodeQueryComponent(doc)}';
    return ParsedWindowOpenIntent(appId: norm, viewportUri: viewport, doc: doc);
  }

  static String? _firstNonEmpty(String? a, String? b) {
    final ta = a?.trim();
    if (ta != null && ta.isNotEmpty) return ta;
    final tb = b?.trim();
    return (tb != null && tb.isNotEmpty) ? tb : null;
  }
}

abstract interface class HostWindowBackend {
  Future<bool> openNativeWindow({
    required String appId,
    required String title,
    required String viewportUri,
  });

  Future<bool> focusNativeWindow(String appId);

  Future<void> closeNativeWindow(String appId);
}

class MethodChannelHostWindowBackend implements HostWindowBackend {
  const MethodChannelHostWindowBackend({
    this.channel = kHostShellChannel,
    this.allowProcessFallback = true,
  });

  final MethodChannel channel;
  final bool allowProcessFallback;

  @override
  Future<bool> openNativeWindow({
    required String appId,
    required String title,
    required String viewportUri,
  }) async {
    try {
      final result = await channel.invokeMethod<bool>('openNativeWindow', {
        'appId': appId,
        'title': title,
        'uri': viewportUri,
      });
      if (result == true) return true;
    } on MissingPluginException {
      assert(true);
    } on PlatformException {
      assert(true);
    }
    if (!allowProcessFallback || kIsWeb) return false;
    return process_spawn.spawnSecondaryWindowProcess(
      appId: appId,
      title: title,
      viewportUri: viewportUri,
    );
  }

  @override
  Future<bool> focusNativeWindow(String appId) async {
    try {
      final result = await channel.invokeMethod<bool>('focusNativeWindow', {
        'appId': appId,
      });
      return result == true;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  @override
  Future<void> closeNativeWindow(String appId) async {
    try {
      await channel.invokeMethod<void>('closeNativeWindow', {'appId': appId});
    } on MissingPluginException {
      return;
    } on PlatformException {
      return;
    }
  }
}
