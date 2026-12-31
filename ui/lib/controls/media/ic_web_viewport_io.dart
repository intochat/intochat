import 'dart:async';
import 'dart:io' show Platform;

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:webview_windows/webview_windows.dart';

import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_error_boundary_card.dart';

Widget buildPlatformWebViewport({
  required String title,
  required String url,
  required VoidCallback onReload,
}) {
  if (Platform.isMacOS) {
    return _MacOsWebViewport(title: title, url: url, onReload: onReload);
  }
  if (Platform.isWindows) {
    return _WindowsWebView2Viewport(title: title, url: url, onReload: onReload);
  }
  return IcErrorBoundaryCard(
    title: 'Could not open $title',
    summary:
        'Embedded WebView is not supported on ${Platform.operatingSystem}.',
    retryLabel: 'Reload',
    onRetry: onReload,
  );
}

final class _MacOsWebViewport extends StatefulWidget {
  const _MacOsWebViewport({
    required this.title,
    required this.url,
    required this.onReload,
  });

  final String title;
  final String url;
  final VoidCallback onReload;

  @override
  State<_MacOsWebViewport> createState() => _MacOsWebViewportState();
}

final class _MacOsWebViewportState extends State<_MacOsWebViewport> {
  MethodChannel? _channel;
  String? _errorDetails;

  @override
  void didUpdateWidget(_MacOsWebViewport old) {
    super.didUpdateWidget(old);
    if (old.url != widget.url) {
      unawaited(_channel?.invokeMethod('loadUrl', {'url': widget.url}));
    }
  }

  void _onPlatformViewCreated(int viewId) {
    final ch = MethodChannel('intochat.os/macos_webview_$viewId');
    _channel = ch;
    ch.setMethodCallHandler((call) async {
      if (call.method == 'onLoadError' && mounted) {
        setState(() => _errorDetails = call.arguments?.toString());
      }
      return null;
    });
    final canvas = mounted
        ? (IcTheme.maybeOf(context)?.colors.canvas ??
              IcPalette.obsidianInk.canvas)
        : IcPalette.obsidianInk.canvas;
    unawaited(
      ch.invokeMethod('setBackgroundColor', {'argb': canvas.toARGB32()}),
    );
  }

  @override
  void dispose() {
    _channel?.setMethodCallHandler(null);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (_errorDetails != null) {
      return IcErrorBoundaryCard(
        title: 'Could not open ${widget.title}',
        summary:
            "Couldn't open ${widget.title}. Check that the page is available and try again.",
        technicalDetails: _errorDetails,
        retryLabel: 'Reload',
        onRetry: widget.onReload,
      );
    }
    return AppKitView(
      viewType: 'intochat.os/macos_webview',
      creationParams: <String, Object>{'url': widget.url},
      creationParamsCodec: const StandardMessageCodec(),
      onPlatformViewCreated: _onPlatformViewCreated,
    );
  }
}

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
  String? _errorDetails;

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
        _errorDetails = null;
      });
    } catch (err) {
      if (!mounted) return;
      setState(() => _errorDetails = '$err');
    }
  }

  @override
  void dispose() {
    unawaited(_controller.dispose());
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (_errorDetails != null) {
      return IcErrorBoundaryCard(
        title: 'Could not open ${widget.title}',
        summary:
            "Couldn't open ${widget.title}. Check that the page is available and try again.",
        technicalDetails: _errorDetails,
        retryLabel: 'Reload',
        onRetry: widget.onReload,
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
