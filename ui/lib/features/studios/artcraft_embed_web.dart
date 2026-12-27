import 'dart:ui_web' as ui_web;

import 'package:flutter/widgets.dart';
import 'package:web/web.dart' as web;

int _iframeCounter = 0;

Widget buildArtCraftEmbed({
  required String studioId,
  required String embedUrl,
  String? documentPath,
  required VoidCallback onReload,
}) => _ArtCraftIframeEmbed(studioId: studioId, embedUrl: embedUrl);

final class _ArtCraftIframeEmbed extends StatefulWidget {
  const _ArtCraftIframeEmbed({
    required this.studioId,
    required this.embedUrl,
  });

  final String studioId;
  final String embedUrl;

  @override
  State<_ArtCraftIframeEmbed> createState() => _ArtCraftIframeEmbedState();
}

final class _ArtCraftIframeEmbedState extends State<_ArtCraftIframeEmbed> {
  late final String _viewType;

  @override
  void initState() {
    super.initState();
    _viewType = 'artcraft-iframe-${widget.studioId}-${_iframeCounter++}';
    ui_web.platformViewRegistry.registerViewFactory(_viewType, (int _) {
      final iframe = web.HTMLIFrameElement()
        ..src = widget.embedUrl
        ..style.border = 'none'
        ..style.width = '100%'
        ..style.height = '100%';
      return iframe;
    });
  }

  @override
  Widget build(BuildContext context) => HtmlElementView(viewType: _viewType);
}
