import 'dart:async';

import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

/// Jailed offscreen WPE WebKit DMA-BUF external texture surface for Sovereign OS
/// (`bwrap --unshare-net --cap-drop ALL`, confined strictly to the Kernel's
/// `/artcraft/*` & `/brains/{id}/browsers/*` UDS proxy with 0% raw WAN access — #938).
class SovereignJailedWpeBrowser extends StatefulWidget {
  const SovereignJailedWpeBrowser({
    super.key,
    required this.uri,
    this.onConnect,
    this.onDisconnect,
    this.onUnavailable,
    this.channel,
  });

  final String uri;
  final Future<void> Function(int, String)? onConnect;
  final Future<void> Function(String)? onDisconnect;
  final Future<void> Function(String)? onUnavailable;
  final MethodChannel? channel;

  @override
  State<SovereignJailedWpeBrowser> createState() =>
      _SovereignJailedWpeBrowserState();
}

class _SovereignJailedWpeBrowserState extends State<SovereignJailedWpeBrowser> {
  static const MethodChannel _defaultChannel = MethodChannel(
    'intochat.os/wpe_webview',
    JSONMethodCodec(),
  );

  MethodChannel get _channel => widget.channel ?? _defaultChannel;
  int? _textureId;
  String? _error;
  final String _sessionId =
      'wpe-${DateTime.now().microsecondsSinceEpoch.toRadixString(16)}';

  @override
  void initState() {
    super.initState();
    unawaited(_spawnJailedWpeWorker());
  }

  @override
  void didUpdateWidget(covariant SovereignJailedWpeBrowser oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.uri != oldWidget.uri &&
        widget.uri.isNotEmpty &&
        _textureId != null) {
      unawaited(
        _channel.invokeMethod<Object?>('navigate', {
          'sessionId': _sessionId,
          'textureId': _textureId,
          'uri': widget.uri,
        }),
      );
    }
  }

  Future<void> _spawnJailedWpeWorker() async {
    try {
      final result = await _channel.invokeMethod<Object?>('createSession', {
        'sessionId': _sessionId,
        'uri': widget.uri,
        'sandboxFlags': const [
          '--unshare-all',
          '--unshare-net',
          '--cap-drop=ALL',
        ],
      });
      final texId = switch (result) {
        final int id => id,
        final Map<Object?, Object?> m when m['textureId'] is int =>
          m['textureId'] as int,
        _ => null,
      };
      if (!mounted) return;
      if (texId == null || texId < 0) {
        const msg = 'Jailed WPE WebKit DMA-BUF worker unavailable.';
        setState(() => _error = msg);
        await widget.onUnavailable?.call(msg);
        return;
      }
      setState(() => _textureId = texId);
      await widget.onConnect?.call(0, _sessionId);
    } catch (err) {
      final msg = 'Jailed WPE WebKit sandbox did not start: $err';
      if (mounted) setState(() => _error = msg);
      await widget.onUnavailable?.call(msg);
    }
  }

  void _forwardPointer(
    String kind,
    Offset localPos, {
    Offset scrollDelta = Offset.zero,
  }) {
    final texId = _textureId;
    if (texId == null) return;
    unawaited(
      _channel.invokeMethod<Object?>('pointerEvent', {
        'sessionId': _sessionId,
        'textureId': texId,
        'kind': kind,
        'x': localPos.dx,
        'y': localPos.dy,
        'scrollDx': scrollDelta.dx,
        'scrollDy': scrollDelta.dy,
      }),
    );
  }

  @override
  void dispose() {
    final texId = _textureId;
    if (texId != null) {
      unawaited(
        _channel.invokeMethod<Object?>('destroySession', {
          'sessionId': _sessionId,
          'textureId': texId,
        }),
      );
      unawaited(widget.onDisconnect?.call(_sessionId));
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (_error != null) {
      return Center(
        key: const ValueKey('sovereign-wpe-browser-error'),
        child: SelectableText(_error!),
      );
    }
    final texId = _textureId;
    if (texId == null) {
      return const Center(
        key: ValueKey('sovereign-wpe-browser-loading'),
        child: CircularProgressIndicator(),
      );
    }
    return Listener(
      key: ValueKey('sovereign-wpe-dmabuf-texture-$texId'),
      behavior: HitTestBehavior.opaque,
      onPointerDown: (e) => _forwardPointer('down', e.localPosition),
      onPointerMove: (e) => _forwardPointer('move', e.localPosition),
      onPointerUp: (e) => _forwardPointer('up', e.localPosition),
      onPointerHover: (e) => _forwardPointer('hover', e.localPosition),
      onPointerSignal: (signal) {
        if (signal is PointerScrollEvent) {
          _forwardPointer(
            'scroll',
            signal.localPosition,
            scrollDelta: signal.scrollDelta,
          );
        }
      },
      child: Texture(textureId: texId),
    );
  }
}
