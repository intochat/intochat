import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/widgets.dart';

import '../../core/design/ic_app_tile.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/transport/host_env.dart';
import 'artcraft_embed_stub.dart'
    if (dart.library.io) 'artcraft_embed_io.dart'
    if (dart.library.js_interop) 'artcraft_embed_web.dart';

/// Real Rust/WASM ArtCraft Studio Viewport (`GridCraft`, `FigCraft`,
/// `EffectCraft`, `PhotoCraft`, `FilmCraft`, etc.).
final class ArtCraftViewportScreen extends StatefulWidget {
  const ArtCraftViewportScreen({
    super.key,
    required this.studioId,
    this.documentPath,
    this.onClose,
  });

  final String studioId;
  final String? documentPath;
  final VoidCallback? onClose;

  static const Set<String> knownStudios = {
    'artcraft',
    'gridcraft',
    'figcraft',
    'effectcraft',
    'photocraft',
    'filmcraft',
    'vectorcraft',
    'lightcraft',
    'designcraft',
    'pdfcraft',
    'wordcraft',
    'soundcraft',
    'deckcraft',
    'cadcraft',
    'texturecraft',
    'materialcraft',
    'solidcraft',
    'sculta',
  };

  static bool isStudioApp(String appId) {
    final norm = appId.trim().toLowerCase().replaceFirst('artcraft.', '');
    return knownStudios.contains(norm);
  }

  static String normalizeStudioId(String appId) =>
      appId.trim().toLowerCase().replaceFirst('artcraft.', '');

  @override
  State<ArtCraftViewportScreen> createState() => _ArtCraftViewportScreenState();
}

final class _ArtCraftViewportScreenState extends State<ArtCraftViewportScreen> {
  int _reloadNonce = 0;

  String get _studio =>
      ArtCraftViewportScreen.normalizeStudioId(widget.studioId);

  String get _title => _studio[0].toUpperCase() + _studio.substring(1);

  String get _embedUrl {
    final base = IntoChatOSHostEnv.resolveBaseUri().toString().replaceAll(
      RegExp(r'/+$'),
      '',
    );
    return '$base/artcraft/$_studio/index.html?host=parent&save=managed';
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final viewport = KeyedSubtree(
      key: ValueKey('artcraft:$_studio:$_reloadNonce'),
      child: buildArtCraftEmbed(
        studioId: _studio,
        embedUrl: _embedUrl,
        documentPath: widget.documentPath,
        onReload: () => setState(() => _reloadNonce++),
      ),
    );
    final showInnerHeader = kIsWeb || widget.onClose != null;
    if (!showInnerHeader) {
      return ColoredBox(color: t.colors.canvas, child: viewport);
    }
    return ColoredBox(
      color: t.colors.canvas,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            height: 44,
            padding: EdgeInsets.symmetric(horizontal: t.space.p14),
            decoration: BoxDecoration(
              color: t.colors.rail,
              border: Border(bottom: BorderSide(color: t.colors.border)),
            ),
            child: Row(
              spacing: t.space.p10,
              children: [
                IcAppTile(
                  brandAsset: 'assets/brands/artcraft/$_studio.png',
                  icon: 'layers',
                  size: 24,
                ),
                Text(_title, style: t.type.h3),
                if (widget.documentPath != null &&
                    widget.documentPath!.isNotEmpty)
                  Expanded(
                    child: Text(
                      widget.documentPath!,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.caption,
                    ),
                  )
                else
                  const Spacer(),
                IcIconButton(
                  icon: 'refresh-cw',
                  tooltip: 'Reload studio',
                  size: 28,
                  onPressed: () => setState(() => _reloadNonce++),
                ),
                if (widget.onClose != null)
                  IcIconButton(
                    icon: 'x',
                    tooltip: 'Close',
                    size: 28,
                    onPressed: widget.onClose,
                  ),
              ],
            ),
          ),
          Expanded(child: viewport),
        ],
      ),
    );
  }
}
