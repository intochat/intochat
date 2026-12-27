import 'dart:ui_web' as ui_web;

import 'package:flutter/widgets.dart';
import 'package:web/web.dart' as web;

Widget buildPlatformWebViewport({
  required String title,
  required String url,
  required VoidCallback onReload,
}) => _WebIframeViewport(title: title, url: url);

final class _WebIframeViewport extends StatefulWidget {
  const _WebIframeViewport({required this.title, required this.url});

  final String title;
  final String url;

  @override
  State<_WebIframeViewport> createState() => _WebIframeViewportState();
}

final class _WebIframeViewportState extends State<_WebIframeViewport> {
  static int _seq = 0;
  late final String _viewType = 'ic-web-viewport-${++_seq}';

  @override
  void initState() {
    super.initState();
    ui_web.platformViewRegistry.registerViewFactory(_viewType, (int _) {
      final iframe = web.HTMLIFrameElement()
        ..src = widget.url
        ..style.border = '0'
        ..style.width = '100%'
        ..style.height = '100%';
      return iframe;
    });
  }

  @override
  Widget build(BuildContext context) => HtmlElementView(viewType: _viewType);
}
