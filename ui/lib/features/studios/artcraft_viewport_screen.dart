import 'dart:async';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_app_tile.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/host_env.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';

import 'artcraft_embed_stub.dart'
    if (dart.library.io) 'artcraft_embed_io.dart'
    if (dart.library.js_interop) 'artcraft_embed_web.dart';

/// Real Rust/WASM ArtCraft Studio Viewport (`GridCraft`, `FigCraft`,
/// `EffectCraft`, `PhotoCraft`, `FilmCraft`, etc.) wired to `craft-web-host`.
final class ArtCraftViewportScreen extends StatefulWidget {
  const ArtCraftViewportScreen({
    super.key,
    required this.studioId,
    this.documentPath,
    this.kernelClient,
    this.windowService,
    this.onClose,
  });

  final String studioId;
  final String? documentPath;
  final KernelClient? kernelClient;
  final DesktopWindowService? windowService;
  final VoidCallback? onClose;

  static const Set<String> knownStudios = {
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
    final norm = normalizeStudioId(appId);
    return knownStudios.contains(norm);
  }

  static String normalizeStudioId(String appId) {
    final base = appId.split('?').first.trim().toLowerCase();
    return base.replaceFirst('artcraft.', '');
  }

  @override
  State<ArtCraftViewportScreen> createState() => _ArtCraftViewportScreenState();
}

final class _ArtCraftViewportScreenState extends State<ArtCraftViewportScreen> {
  int _reloadNonce = 0;
  bool _dirty = false;

  String get _studio =>
      ArtCraftViewportScreen.normalizeStudioId(widget.studioId);

  String get _title => _studio[0].toUpperCase() + _studio.substring(1);

  String _docBaseName() {
    final raw = widget.documentPath?.trim() ?? '';
    if (raw.isEmpty) return '';
    final normalized = raw.replaceAll('\\', '/');
    final idx = normalized.lastIndexOf('/');
    return idx >= 0 && idx + 1 < normalized.length
        ? normalized.substring(idx + 1)
        : normalized;
  }

  String _buildEmbedUrl(IcThemeData t) {
    final base = IntoChatOSHostEnv.resolveBaseUri().toString().replaceAll(
      RegExp(r'/+$'),
      '',
    );
    final query = <String, String>{
      'theme': t.brightness == Brightness.dark ? 'dark' : 'light',
      if (widget.kernelClient?.displayName?.isNotEmpty == true)
        'author': widget.kernelClient!.displayName!,
      if (widget.kernelClient?.brainId.isNotEmpty == true)
        'brain': widget.kernelClient!.brainId,
      if (widget.documentPath != null && widget.documentPath!.trim().isNotEmpty)
        'doc': widget.documentPath!.trim(),
    };
    return Uri.parse('$base/artcraft/$_studio/host.html')
        .replace(queryParameters: query)
        .toString();
  }

  void _handleDirtyChanged(bool dirty) {
    if (_dirty == dirty) return;
    if (mounted) {
      setState(() => _dirty = dirty);
    }
    if (!kIsWeb) {
      final svc = widget.windowService ?? DesktopWindowService();
      final doc = _docBaseName();
      final baseTitle = doc.isNotEmpty ? '$doc — $_title' : _title;
      unawaited(svc.setWindowTitle(dirty ? '• $baseTitle' : baseTitle));
      unawaited(svc.setWindowDirty(dirty));
    }
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final embedUrl = _buildEmbedUrl(t);
    final viewport = KeyedSubtree(
      key: ValueKey('artcraft:$_studio:$_reloadNonce'),
      child: buildArtCraftEmbed(
        studioId: _studio,
        embedUrl: embedUrl,
        documentPath: widget.documentPath,
        kernelClient: widget.kernelClient,
        onDirtyChanged: _handleDirtyChanged,
        onReload: () => setState(() => _reloadNonce++),
      ),
    );
    // Zero duplicate 44px inner titlebar on native desktop (!kIsWeb).
    final showInnerHeader = kIsWeb && widget.onClose != null;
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
                Text(_dirty ? '• $_title' : _title, style: t.type.h3),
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
