import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:webview_windows/webview_windows.dart';

import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';

Widget buildPlatformWebViewport({
  required String title,
  required String url,
  required VoidCallback onReload,
}) => _WindowsWebView2Viewport(title: title, url: url, onReload: onReload);

final class _WindowsWebView2Viewport extends StatefulWidget {
  const _WindowsWebView2Viewport({
    required this.title,
    required this.url,
    required this.onReload,
  });

  final String title;
  final String url;
  final VoidCallback onReload;

  @override
  State<_WindowsWebView2Viewport> createState() =>
      _WindowsWebView2ViewportState();
}

final class _WindowsWebView2ViewportState
    extends State<_WindowsWebView2Viewport> {
  final WebviewController _controller = WebviewController();
  bool _ready = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    unawaited(_init());
  }

  @override
  void didUpdateWidget(_WindowsWebView2Viewport old) {
    super.didUpdateWidget(old);
    if (old.url != widget.url && _ready) {
      unawaited(_controller.loadUrl(widget.url));
    }
  }

  Future<void> _init() async {
    try {
      await _controller.initialize();
      final canvas = mounted
          ? (IcTheme.maybeOf(context)?.colors.canvas ??
                IcPalette.obsidianInk.canvas)
          : IcPalette.obsidianInk.canvas;
      await _controller.setBackgroundColor(canvas);
      await _controller.setPopupWindowPolicy(WebviewPopupWindowPolicy.deny);
      await _controller.loadUrl(widget.url);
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
          padding: EdgeInsets.all(t.space.p16),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            spacing: t.space.p8,
            children: [
              Text(widget.title, style: t.type.h3),
              Text(widget.url, style: t.type.caption),
              IcButton(
                label: 'Reload',
                size: IcControlSize.sm,
                onPressed: widget.onReload,
              ),
            ],
          ),
        ),
      );
    }
    if (!_ready) {
      return Center(
        child: IcStatusPill(
          label: 'Loading ${widget.url}…',
          tone: IcStatusTone.thinking,
        ),
      );
    }
    return Webview(_controller);
  }
}
