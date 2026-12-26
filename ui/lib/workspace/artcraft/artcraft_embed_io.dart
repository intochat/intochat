import 'dart:async';
import 'dart:io' show Platform;

import 'package:flutter/widgets.dart';
import 'package:webview_windows/webview_windows.dart';

import 'artcraft_native_canvas.dart';

Widget buildArtCraftEmbed({
  required String studioId,
  required String embedUrl,
  required Map<String, dynamic>? studioState,
  required bool loading,
  required String? error,
  required VoidCallback onReload,
}) {
  if (Platform.isWindows &&
      !Platform.environment.containsKey('FLUTTER_TEST') &&
      embedUrl.trim().isNotEmpty) {
    return _ArtCraftWindowsWebView2(
      studioId: studioId,
      embedUrl: embedUrl,
      studioState: studioState,
      loading: loading,
      error: error,
      onReload: onReload,
    );
  }
  return ArtCraftNativeCanvas(
    studioId: studioId,
    embedUrl: embedUrl,
    studioState: studioState,
    loading: loading,
    error: error,
    onReload: onReload,
  );
}

class _ArtCraftWindowsWebView2 extends StatefulWidget {
  const _ArtCraftWindowsWebView2({
    required this.studioId,
    required this.embedUrl,
    required this.studioState,
    required this.loading,
    required this.error,
    required this.onReload,
  });

  final String studioId;
  final String embedUrl;
  final Map<String, dynamic>? studioState;
  final bool loading;
  final String? error;
  final VoidCallback onReload;

  @override
  State<_ArtCraftWindowsWebView2> createState() =>
      _ArtCraftWindowsWebView2State();
}

class _ArtCraftWindowsWebView2State extends State<_ArtCraftWindowsWebView2> {
  final WebviewController _controller = WebviewController();
  StreamSubscription<dynamic>? _messageSub;
  bool _ready = false;
  bool _fallback = false;

  @override
  void initState() {
    super.initState();
    unawaited(_initWebView());
  }

  Future<void> _initWebView() async {
    try {
      await _controller.initialize();
      await _controller.setBackgroundColor(const Color.fromARGB(0, 0, 0, 0));
      await _controller.setPopupWindowPolicy(WebviewPopupWindowPolicy.deny);
      _messageSub = _controller.webMessage.listen((_) {
        if (mounted) widget.onReload();
      });
      await _controller.loadUrl(widget.embedUrl);
      if (mounted) {
        setState(() => _ready = true);
      }
    } catch (_) {
      if (mounted) {
        setState(() => _fallback = true);
      }
    }
  }

  @override
  void didUpdateWidget(covariant _ArtCraftWindowsWebView2 oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (_ready && oldWidget.embedUrl != widget.embedUrl) {
      unawaited(_controller.loadUrl(widget.embedUrl));
    }
  }

  @override
  void dispose() {
    unawaited(_messageSub?.cancel());
    if (_ready) {
      unawaited(_controller.dispose());
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (_fallback || !_ready) {
      return ArtCraftNativeCanvas(
        studioId: widget.studioId,
        embedUrl: widget.embedUrl,
        studioState: widget.studioState,
        loading: widget.loading,
        error: widget.error,
        onReload: widget.onReload,
      );
    }
    return Webview(_controller);
  }
}
