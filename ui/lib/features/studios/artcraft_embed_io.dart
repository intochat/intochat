import 'dart:async';
import 'dart:convert';

import 'package:flutter/widgets.dart';
import 'package:webview_windows/webview_windows.dart';

import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';

Widget buildArtCraftEmbed({
  required String studioId,
  required String embedUrl,
  String? documentPath,
  KernelClient? kernelClient,
  ValueChanged<bool>? onDirtyChanged,
  required VoidCallback onReload,
}) => _ArtCraftWebView2Embed(
  studioId: studioId,
  embedUrl: embedUrl,
  documentPath: documentPath,
  kernelClient: kernelClient,
  onDirtyChanged: onDirtyChanged,
  onReload: onReload,
);

final class _ArtCraftWebView2Embed extends StatefulWidget {
  const _ArtCraftWebView2Embed({
    required this.studioId,
    required this.embedUrl,
    this.documentPath,
    this.kernelClient,
    this.onDirtyChanged,
    required this.onReload,
  });

  final String studioId;
  final String embedUrl;
  final String? documentPath;
  final KernelClient? kernelClient;
  final ValueChanged<bool>? onDirtyChanged;
  final VoidCallback onReload;

  @override
  State<_ArtCraftWebView2Embed> createState() => _ArtCraftWebView2EmbedState();
}

final class _ArtCraftWebView2EmbedState extends State<_ArtCraftWebView2Embed> {
  final WebviewController _controller = WebviewController();
  StreamSubscription<dynamic>? _webMsgSub;
  bool _ready = false;
  bool _wasmReady = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    unawaited(_init());
  }

  Future<void> _init() async {
    try {
      await _controller.initialize();
      final canvas = mounted
          ? (IcTheme.maybeOf(context)?.colors.canvas ?? IcPalette.obsidianInk.canvas)
          : IcPalette.obsidianInk.canvas;
      await _controller.setBackgroundColor(canvas);
      await _controller.setPopupWindowPolicy(WebviewPopupWindowPolicy.deny);
      _webMsgSub = _controller.webMessage.listen((raw) {
        unawaited(_handleWebMessage(raw));
      });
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

  Future<void> _handleWebMessage(dynamic raw) async {
    Map<String, dynamic> msg;
    try {
      if (raw is Map) {
        msg = Map<String, dynamic>.from(raw);
      } else if (raw is String && raw.isNotEmpty) {
        final decoded = jsonDecode(raw);
        if (decoded is! Map) return;
        msg = Map<String, dynamic>.from(decoded);
      } else {
        return;
      }
    } catch (_) {
      return;
    }

    final type = '${msg['type'] ?? ''}';
    final docPath = widget.documentPath?.trim() ?? '';
    final client = widget.kernelClient;

    if (type == '${widget.studioId}:ready') {
      if (mounted && !_wasmReady) {
        setState(() => _wasmReady = true);
      }
      if (docPath.isNotEmpty && client != null) {
        try {
          final bytes = await client.readLeasedFileBytes(
            studioId: widget.studioId,
            documentPath: docPath,
          );
          final normalized = docPath.replaceAll('\\', '/');
          final name = normalized.contains('/')
              ? normalized.substring(normalized.lastIndexOf('/') + 1)
              : normalized;
          await _controller.postWebMessage(
            jsonEncode({
              'type': '${widget.studioId}:open',
              'name': name,
              'base64': base64Encode(bytes),
            }),
          );
        } catch (_) {}
      }
    } else if (type == '${widget.studioId}:save') {
      final b64 = msg['base64']?.toString() ?? '';
      final saveId = msg['id']?.toString() ?? '';
      final saveAs = msg['saveAs'] == true;
      if (docPath.isNotEmpty && client != null && b64.isNotEmpty) {
        try {
          final bytes = base64Decode(b64);
          await client.writeLeasedFileBytesAtomic(
            studioId: widget.studioId,
            documentPath: docPath,
            bytes: bytes,
            saveId: saveId,
            saveAs: saveAs,
          );
          await _controller.postWebMessage(
            jsonEncode({
              'type': '${widget.studioId}:saved',
              'id': saveId,
              'ok': true,
            }),
          );
          widget.onDirtyChanged?.call(false);
        } catch (_) {}
      }
    } else if (type == '${widget.studioId}:dirty') {
      widget.onDirtyChanged?.call(msg['dirty'] == true);
    }
  }

  @override
  void dispose() {
    unawaited(_webMsgSub?.cancel());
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
    return Stack(
      fit: StackFit.expand,
      children: [
        Webview(_controller),
        Positioned(
          right: 12,
          bottom: 10,
          child: IgnorePointer(
            child: IcStatusPill(
              label: _wasmReady
                  ? 'craft-web-host · Direct Ctrl+S'
                  : 'Initializing ${widget.studioId}…',
              tone: _wasmReady ? IcStatusTone.done : IcStatusTone.thinking,
            ),
          ),
        ),
      ],
    );
  }
}
