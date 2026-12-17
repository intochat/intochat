import 'dart:async';

import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

/// Isolated Bare-Metal Wayland `DMA-BUF` external texture compartment surface
/// (e.g. interactive `app.blender` jailed with `--unshare-net` and dedicated
/// `/run/intochat/wayland-<windowId>.sock` Wayland display socket).
///
/// On Bare-Metal `ui/drm`, binds zero-copy `linux-dmabuf-unstable-v1` GPU
/// frames directly into Flutter's Impeller scene graph via [Texture] and
/// forwards pointer and keyboard input over `intochat.os/wayland_compartment`.
/// On hosted desktop/web postures where the Wayland DRM embedder is absent,
/// renders a graceful status card using `UiColors` / `UiTokens` / `UiType`.
class WaylandDmaBufCompartment extends StatefulWidget {
  const WaylandDmaBufCompartment({
    super.key,
    required this.windowId,
    this.appId = 'blender',
    this.title = 'Blender 3D Compartment',
    this.workspacePath = '/work',
    this.documentPath,
    this.channel,
    this.onConnected,
    this.onDisconnected,
    this.onUnavailable,
  });

  final String windowId;
  final String appId;
  final String title;
  final String workspacePath;
  final String? documentPath;
  final MethodChannel? channel;
  final ValueChanged<int>? onConnected;
  final VoidCallback? onDisconnected;
  final ValueChanged<String>? onUnavailable;

  static const MethodChannel defaultChannel = MethodChannel(
    'intochat.os/wayland_compartment',
    JSONMethodCodec(),
  );

  String get waylandSocketPath => '/run/intochat/wayland-$windowId.sock';

  @override
  State<WaylandDmaBufCompartment> createState() =>
      _WaylandDmaBufCompartmentState();
}

class _WaylandDmaBufCompartmentState extends State<WaylandDmaBufCompartment> {
  final FocusNode _focusNode = FocusNode();
  int? _textureId;
  String? _unavailableReason;
  bool _starting = true;

  MethodChannel get _channel =>
      widget.channel ?? WaylandDmaBufCompartment.defaultChannel;

  @override
  void initState() {
    super.initState();
    unawaited(_createCompartment());
  }

  @override
  void didUpdateWidget(covariant WaylandDmaBufCompartment oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.documentPath != oldWidget.documentPath &&
        widget.documentPath != null &&
        _textureId != null) {
      unawaited(
        _channel.invokeMethod<Object?>('openDocument', {
          'windowId': widget.windowId,
          'textureId': _textureId,
          'documentPath': widget.documentPath,
        }),
      );
    }
  }

  Future<void> _createCompartment() async {
    setState(() {
      _starting = true;
      _unavailableReason = null;
    });
    try {
      final result = await _channel.invokeMethod<Object?>('createCompartment', {
        'windowId': widget.windowId,
        'appId': widget.appId,
        'socketPath': widget.waylandSocketPath,
        'workspacePath': widget.workspacePath,
        if (widget.documentPath != null) 'documentPath': widget.documentPath,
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
        const msg =
            'Wayland DMA-BUF compositor channel is inactive on this host posture.';
        setState(() {
          _starting = false;
          _unavailableReason = msg;
        });
        widget.onUnavailable?.call(msg);
        return;
      }
      setState(() {
        _starting = false;
        _textureId = texId;
      });
      widget.onConnected?.call(texId);
    } catch (err) {
      const fallback =
          'Hosted posture detected — Wayland DMA-BUF compartment runs on Bare-Metal Linux DRM.';
      final reason = err is MissingPluginException ? fallback : '$err';
      if (mounted) {
        setState(() {
          _starting = false;
          _unavailableReason = reason;
        });
      }
      widget.onUnavailable?.call(reason);
    }
  }

  void _forwardPointer(
    String kind,
    Offset localPos, {
    int buttons = 0,
    Offset scrollDelta = Offset.zero,
  }) {
    final texId = _textureId;
    if (texId == null) return;
    unawaited(
      _channel.invokeMethod<Object?>('pointerEvent', {
        'windowId': widget.windowId,
        'textureId': texId,
        'kind': kind,
        'x': localPos.dx,
        'y': localPos.dy,
        'buttons': buttons,
        'scrollDx': scrollDelta.dx,
        'scrollDy': scrollDelta.dy,
      }),
    );
  }

  KeyEventResult _handleKeyEvent(FocusNode node, KeyEvent event) {
    final texId = _textureId;
    if (texId == null) return KeyEventResult.ignored;
    final kind = switch (event) {
      KeyDownEvent() => 'down',
      KeyUpEvent() => 'up',
      KeyRepeatEvent() => 'repeat',
      _ => 'unknown',
    };
    unawaited(
      _channel.invokeMethod<Object?>('keyEvent', {
        'windowId': widget.windowId,
        'textureId': texId,
        'kind': kind,
        'keyId': event.logicalKey.keyId,
        'character': event.character,
      }),
    );
    return KeyEventResult.handled;
  }

  @override
  void dispose() {
    final texId = _textureId;
    _focusNode.dispose();
    if (texId != null) {
      unawaited(
        _channel.invokeMethod<Object?>('destroyCompartment', {
          'windowId': widget.windowId,
          'textureId': texId,
        }),
      );
      widget.onDisconnected?.call();
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    if (_starting) {
      return ColoredBox(
        key: const ValueKey('wayland-compartment-loading'),
        color: c.surfacePage,
        child: const Center(
          child: UiLottie(
            asset: 'assets/lottie/loading_orbit.json',
            width: 44,
            height: 44,
            fallbackIcon: 'boxes',
          ),
        ),
      );
    }

    final texId = _textureId;
    if (texId == null) {
      return ColoredBox(
        key: const ValueKey('wayland-compartment-fallback'),
        color: c.surfacePage,
        child: Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 480),
            child: Container(
              margin: EdgeInsets.all(tokens.p16),
              padding: EdgeInsets.all(tokens.p16),
              decoration: BoxDecoration(
                color: c.surfaceCard,
                borderRadius: BorderRadius.circular(tokens.card),
                border: Border.all(color: c.borderHairline),
              ),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    children: [
                      Icon(LucideIcons.boxes, size: 18, color: c.accent),
                      SizedBox(width: tokens.p8),
                      Expanded(
                        child: Text(
                          widget.title,
                          style: UiType.textStyle(
                            14,
                            weight: FontWeight.w700,
                            color: c.textStrong,
                          ),
                        ),
                      ),
                      const TagPill(
                        label: '--unshare-net',
                        tone: TagTone.accent,
                      ),
                    ],
                  ),
                  SizedBox(height: tokens.p8),
                  Text(
                    _unavailableReason ?? 'Isolated Wayland DMA-BUF compartment ready on Bare-Metal DRM.',
                    style: UiType.textStyle(12.5, color: c.textMuted),
                  ),
                  SizedBox(height: tokens.p8),
                  Text(
                    'Socket: ${widget.waylandSocketPath}',
                    style: UiType.tabularStyle(11.5, color: c.textSubtle),
                  ),
                  if (widget.documentPath != null) ...[
                    const SizedBox(height: 4),
                    Text(
                      'Scene: ${widget.documentPath}',
                      style: UiType.tabularStyle(11.5, color: c.textBody),
                    ),
                  ],
                  SizedBox(height: tokens.p12),
                  UiMixButton.preset(
                    key: const ValueKey('wayland-compartment-retry-btn'),
                    label: 'Retry Compartment',
                    style: UiMixButtonStyle.secondary,
                    compact: true,
                    iconData: LucideIcons.rotateCw,
                    onPressed: () => unawaited(_createCompartment()),
                  ),
                ],
              ),
            ),
          ),
        ),
      );
    }

    return Focus(
      focusNode: _focusNode,
      onKeyEvent: _handleKeyEvent,
      child: Listener(
        key: ValueKey('wayland-dmabuf-texture-$texId'),
        behavior: HitTestBehavior.opaque,
        onPointerDown: (e) {
          _focusNode.requestFocus();
          _forwardPointer('down', e.localPosition, buttons: e.buttons);
        },
        onPointerMove: (e) =>
            _forwardPointer('move', e.localPosition, buttons: e.buttons),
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
      ),
    );
  }
}
