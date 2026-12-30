import 'dart:async';
import 'dart:js_interop';
import 'dart:ui_web' as ui_web;

import 'package:flutter/widgets.dart';
import 'package:web/web.dart' as web;

import 'package:intochat_os_flutter_shell/features/studios/artcraft_embed_controller.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';

int _iframeCounter = 0;

Widget buildArtCraftEmbed({
  required String studioId,
  required String embedUrl,
  String? documentPath,
  KernelClient? kernelClient,
  ArtCraftEmbedController? controller,
  ValueChanged<bool>? onDirtyChanged,
  ValueChanged<String>? onDocumentChanged,
  void Function(String saveId, String suggestedName, String currentPath)?
  onPickSaveTarget,
  void Function(String reqId, String accept, bool multiple)? onRequestFsOpen,
  required VoidCallback onReload,
}) => _ArtCraftIframeEmbed(
  studioId: studioId,
  embedUrl: embedUrl,
  controller: controller,
  onDirtyChanged: onDirtyChanged,
  onDocumentChanged: onDocumentChanged,
  onPickSaveTarget: onPickSaveTarget,
  onRequestFsOpen: onRequestFsOpen,
);

final class _ArtCraftIframeEmbed extends StatefulWidget {
  const _ArtCraftIframeEmbed({
    required this.studioId,
    required this.embedUrl,
    this.controller,
    this.onDirtyChanged,
    this.onDocumentChanged,
    this.onPickSaveTarget,
    this.onRequestFsOpen,
  });

  final String studioId;
  final String embedUrl;
  final ArtCraftEmbedController? controller;
  final ValueChanged<bool>? onDirtyChanged;
  final ValueChanged<String>? onDocumentChanged;
  final void Function(String saveId, String suggestedName, String currentPath)?
  onPickSaveTarget;
  final void Function(String reqId, String accept, bool multiple)?
  onRequestFsOpen;

  @override
  State<_ArtCraftIframeEmbed> createState() => _ArtCraftIframeEmbedState();
}

final class _ArtCraftIframeEmbedState extends State<_ArtCraftIframeEmbed> {
  late final String _viewType;
  web.HTMLIFrameElement? _iframe;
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
      _iframe = iframe;
      return iframe;
    });
    widget.controller?.attach(
      completeSaveTarget: (saveId, path, {cancelled = false}) async {
        _iframe?.contentWindow?.postMessage(
          {
            'type': '${widget.studioId}:save-target-picked',
            'id': saveId,
            'path': path ?? '',
            'cancelled': cancelled,
          }.jsify(),
          '*'.toJS,
        );
      },
      completeFsOpen: (reqId, paths, {cancelled = false}) async {
        _iframe?.contentWindow?.postMessage(
          {
            'type': '${widget.studioId}:fs-open-result',
            'reqId': reqId,
            'paths': paths,
            'cancelled': cancelled,
          }.jsify(),
          '*'.toJS,
        );
      },
      openDocumentPath: (path) async {
        _iframe?.contentWindow?.postMessage(
          {
            'type': '${widget.studioId}:open-path',
            'path': path,
          }.jsify(),
          '*'.toJS,
        );
      },
    );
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
            } else if (type == '${widget.studioId}:pick-save-target') {
              widget.onPickSaveTarget?.call(
                '${raw['id'] ?? ''}',
                '${raw['suggestedName'] ?? ''}',
                '${raw['currentPath'] ?? ''}',
              );
            } else if (type == '${widget.studioId}:fs-open') {
              widget.onRequestFsOpen?.call(
                '${raw['reqId'] ?? ''}',
                '${raw['accept'] ?? ''}',
                raw['multiple'] == true,
              );
            } else if (type == '${widget.studioId}:doc-changed') {
              final p = '${raw['path'] ?? ''}'.trim();
              if (p.isNotEmpty) widget.onDocumentChanged?.call(p);
            }
          }
        });
  }

  @override
  void dispose() {
    widget.controller?.detach();
    unawaited(_msgSub?.cancel());
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => HtmlElementView(viewType: _viewType);
}
