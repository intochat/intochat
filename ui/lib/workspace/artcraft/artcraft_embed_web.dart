import 'dart:ui_web' as ui_web;

import 'package:flutter/material.dart';
import 'package:web/web.dart' as web;

final Set<String> _registeredArtCraftViews = <String>{};

Widget buildArtCraftEmbed({
  required String studioId,
  required String embedUrl,
  required Map<String, dynamic>? studioState,
  required bool loading,
  required String? error,
  required VoidCallback onReload,
}) {
  return _ArtCraftWebEmbed(studioId: studioId, embedUrl: embedUrl);
}

class _ArtCraftWebEmbed extends StatefulWidget {
  const _ArtCraftWebEmbed({
    required this.studioId,
    required this.embedUrl,
  });

  final String studioId;
  final String embedUrl;

  @override
  State<_ArtCraftWebEmbed> createState() => _ArtCraftWebEmbedState();
}

class _ArtCraftWebEmbedState extends State<_ArtCraftWebEmbed> {
  late String _viewType;

  @override
  void initState() {
    super.initState();
    _registerView();
  }

  @override
  void didUpdateWidget(covariant _ArtCraftWebEmbed oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.embedUrl != widget.embedUrl ||
        oldWidget.studioId != widget.studioId) {
      _registerView();
    }
  }

  void _registerView() {
    final key =
        'artcraft-iframe-${widget.studioId}-${widget.embedUrl.hashCode}';
    _viewType = key;
    if (_registeredArtCraftViews.add(key)) {
      final url = widget.embedUrl;
      ui_web.platformViewRegistry.registerViewFactory(key, (int viewId) {
        final iframe = web.HTMLIFrameElement()
          ..src = url
          ..style.border = 'none'
          ..style.width = '100%'
          ..style.height = '100%'
          ..allow = 'clipboard-read; clipboard-write';
        return iframe;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return HtmlElementView(
      key: ValueKey(_viewType),
      viewType: _viewType,
    );
  }
}
