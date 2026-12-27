import 'dart:async';
import 'dart:js_interop';
import 'dart:ui_web' as ui_web;

import 'package:flutter/widgets.dart';
import 'package:web/web.dart' as web;

import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';

int _iframeCounter = 0;

Widget buildArtCraftEmbed({
  required String studioId,
  required String embedUrl,
  String? documentPath,
  KernelClient? kernelClient,
  ValueChanged<bool>? onDirtyChanged,
  required VoidCallback onReload,
}) => _ArtCraftIframeEmbed(
  studioId: studioId,
  embedUrl: embedUrl,
  onDirtyChanged: onDirtyChanged,
);

final class _ArtCraftIframeEmbed extends StatefulWidget {
  const _ArtCraftIframeEmbed({
    required this.studioId,
    required this.embedUrl,
    this.onDirtyChanged,
  });

  final String studioId;
  final String embedUrl;
  final ValueChanged<bool>? onDirtyChanged;

  @override
  State<_ArtCraftIframeEmbed> createState() => _ArtCraftIframeEmbedState();
}

final class _ArtCraftIframeEmbedState extends State<_ArtCraftIframeEmbed> {
  late final String _viewType;
  StreamSubscription<web.MessageEvent>? _msgSub;

  @override
  void initState() {
    super.initState();
    _viewType = 'artcraft-iframe-${widget.studioId}-${_iframeCounter++}';
    ui_web.platformViewRegistry.registerViewFactory(_viewType, (int _) {
      final iframe = web.HTMLIFrameElement()
        ..src = widget.embedUrl
        ..allow = 'fullscreen; clipboard-read; clipboard-write'
        ..style.border = 'none'
        ..style.width = '100%'
        ..style.height = '100%';
      return iframe;
    });
    _msgSub = web.EventStreamProviders.messageEvent
        .forTarget(web.window)
        .listen((ev) {
          final raw = ev.data.dartify();
          if (raw is Map) {
            final type = '${raw['type'] ?? ''}';
            if (type == '${widget.studioId}:dirty') {
              widget.onDirtyChanged?.call(raw['dirty'] == true);
            } else if (type == '${widget.studioId}:saved') {
              widget.onDirtyChanged?.call(false);
            }
          }
        });
  }

  @override
  void dispose() {
    unawaited(_msgSub?.cancel());
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => HtmlElementView(viewType: _viewType);
}
