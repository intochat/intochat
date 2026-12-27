import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:webview_windows/webview_windows.dart';

import '../../core/design/ic_palette.dart';
import '../../core/design/ic_theme.dart';
import '../../core/kit/ic_button.dart';
import '../../core/kit/ic_status.dart';

Widget buildArtCraftEmbed({
  required String studioId,
  required String embedUrl,
  String? documentPath,
  required VoidCallback onReload,
}) => _ArtCraftWebView2Embed(
  studioId: studioId,
  embedUrl: embedUrl,
  documentPath: documentPath,
  onReload: onReload,
);

final class _ArtCraftWebView2Embed extends StatefulWidget {
  const _ArtCraftWebView2Embed({
    required this.studioId,
    required this.embedUrl,
    this.documentPath,
    required this.onReload,
  });

  final String studioId;
  final String embedUrl;
  final String? documentPath;
  final VoidCallback onReload;

  @override
  State<_ArtCraftWebView2Embed> createState() => _ArtCraftWebView2EmbedState();
}

final class _ArtCraftWebView2EmbedState extends State<_ArtCraftWebView2Embed> {
  final WebviewController _controller = WebviewController();
  bool _ready = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    unawaited(_init());
  }

  Future<void> _init() async {
    try {
      await _controller.initialize();
      await _controller.setBackgroundColor(const Color(0xFF17140F));
      await _controller.setPopupWindowPolicy(WebviewPopupWindowPolicy.deny);
      await _controller.loadUrl(widget.embedUrl);
      if (!mounted) return;
      setState(() {
        _ready = true;
        _error = null;
      });
    } catch (err) {
      if (!mounted) return;
      setState(() => _error = err.toString());
    }
  }

  @override
  void dispose() {
    unawaited(_controller.dispose());
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    if (_error != null) {
      return Center(
        child: Padding(
          padding: EdgeInsets.all(t.space.p24),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            spacing: t.space.p12,
            children: [
              Text(
                'Could not initialize ${widget.studioId} WebView2',
                style: t.type.h2,
              ),
              Text(
                _error!,
                style: t.type.bodyMuted,
                textAlign: TextAlign.center,
              ),
              IcButton(label: 'Reload Studio', onPressed: widget.onReload),
            ],
          ),
        ),
      );
    }
    if (!_ready) {
      return Center(
        child: IcStatusPill(
          label: 'Loading ${widget.studioId} WASM studio…',
          tone: IcStatusTone.thinking,
        ),
      );
    }
    return Webview(_controller);
  }
}
