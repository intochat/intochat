import 'dart:async';
import 'dart:convert';

import 'package:flutter/widgets.dart';
import 'package:webview_windows/webview_windows.dart';

import 'package:intochat_os_flutter_shell/runtime/errors/friendly_error_formatter.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/features/studios/artcraft_embed_controller.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';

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
}) => _ArtCraftWebView2Embed(
  studioId: studioId,
  embedUrl: embedUrl,
  documentPath: documentPath,
  kernelClient: kernelClient,
  controller: controller,
  onDirtyChanged: onDirtyChanged,
  onDocumentChanged: onDocumentChanged,
  onPickSaveTarget: onPickSaveTarget,
  onRequestFsOpen: onRequestFsOpen,
  onReload: onReload,
);

final class _ArtCraftWebView2Embed extends StatefulWidget {
  const _ArtCraftWebView2Embed({
    required this.studioId,
    required this.embedUrl,
    this.documentPath,
    this.kernelClient,
    this.controller,
    this.onDirtyChanged,
    this.onDocumentChanged,
    this.onPickSaveTarget,
    this.onRequestFsOpen,
    required this.onReload,
  });

  final String studioId;
  final String embedUrl;
  final String? documentPath;
  final KernelClient? kernelClient;
  final ArtCraftEmbedController? controller;
  final ValueChanged<bool>? onDirtyChanged;
  final ValueChanged<String>? onDocumentChanged;
  final void Function(String saveId, String suggestedName, String currentPath)?
  onPickSaveTarget;
  final void Function(String reqId, String accept, bool multiple)?
  onRequestFsOpen;
  final VoidCallback onReload;

  @override
  State<_ArtCraftWebView2Embed> createState() => _ArtCraftWebView2EmbedState();
}

final class _ArtCraftWebView2EmbedState extends State<_ArtCraftWebView2Embed> {
  final WebviewController _controller = WebviewController();
  StreamSubscription<dynamic>? _webMsgSub;
  bool _ready = false;
  String? _error;
  String? _fileError;
  String? _leaseRequiredFolder;
  String? _activeDocPath;

  @override
  void initState() {
    super.initState();
    _activeDocPath = widget.documentPath?.trim();
    widget.controller?.attach(
      completeSaveTarget: _sendSaveTargetPicked,
      completeFsOpen: _sendFsOpenResult,
      openDocumentPath: _openDocument,
    );
    unawaited(_init());
  }

  Future<Map<String, String>> _authPayload() async {
    final client = widget.kernelClient;
    if (client == null) return const {};
    await client.ensureAuthenticated();
    return {
      'presenceToken': client.presenceToken ?? '',
      'brain': client.brainId,
    };
  }

  Future<void> _sendSaveTargetPicked(
    String saveId,
    String? path, {
    bool cancelled = false,
  }) async {
    final auth = await _authPayload();
    await _controller.postWebMessage(
      jsonEncode({
        'type': '${widget.studioId}:save-target-picked',
        'id': saveId,
        'path': path ?? '',
        'cancelled': cancelled,
        ...auth,
      }),
    );
  }

  Future<void> _sendFsOpenResult(
    String reqId,
    List<String> paths, {
    bool cancelled = false,
  }) async {
    final auth = await _authPayload();
    await _controller.postWebMessage(
      jsonEncode({
        'type': '${widget.studioId}:fs-open-result',
        'reqId': reqId,
        'paths': paths,
        'cancelled': cancelled,
        ...auth,
      }),
    );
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
      final friendly = FriendlyErrorFormatter.format(
        err,
        action: 'open ${widget.studioId}',
      );
      setState(() => _error = friendly.summary);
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
    final docPath = (_activeDocPath ?? widget.documentPath ?? '').trim();
    final client = widget.kernelClient;

    if (type == '${widget.studioId}:ready') {
      if (client != null) {
        await client.ensureAuthenticated();
        await _controller.postWebMessage(
          jsonEncode({
            'type': '${widget.studioId}:auth',
            'presenceToken': client.presenceToken ?? '',
            'brain': client.brainId,
          }),
        );
      }
      if (docPath.isNotEmpty && client != null) {
        await _openDocument(docPath);
      }
    } else if (type == '${widget.studioId}:fs-open') {
      final reqId = msg['reqId']?.toString() ?? '';
      final accept = msg['accept']?.toString() ?? '';
      final multiple = msg['multiple'] == true;
      widget.onRequestFsOpen?.call(reqId, accept, multiple);
    } else if (type == '${widget.studioId}:saved') {
      if (msg['ok'] != false) {
        if (mounted) {
          setState(() {
            _fileError = null;
            _leaseRequiredFolder = null;
          });
        }
        widget.onDirtyChanged?.call(false);
      }
    } else if (type == '${widget.studioId}:save-error') {
      final errText =
          msg['message']?.toString() ?? 'Failed to save studio document.';
      final folder = msg['folder']?.toString() ?? '';
      if (mounted) {
        setState(() {
          _fileError = errText;
          _leaseRequiredFolder = folder.isNotEmpty ? folder : null;
        });
      }
    } else if (type == '${widget.studioId}:pick-save-target') {
      final saveId = msg['id']?.toString() ?? '';
      final suggestedName = msg['suggestedName']?.toString() ?? '';
      final currentPath = msg['currentPath']?.toString() ?? docPath;
      widget.onPickSaveTarget?.call(saveId, suggestedName, currentPath);
    } else if (type == '${widget.studioId}:doc-changed') {
      final nextPath = msg['path']?.toString().trim() ?? '';
      if (nextPath.isNotEmpty) {
        _activeDocPath = nextPath;
        widget.onDocumentChanged?.call(nextPath);
      }
    } else if (type == '${widget.studioId}:reload') {
      final reloadPath = (msg['path']?.toString() ?? docPath).trim();
      if (reloadPath.isNotEmpty && client != null) {
        _activeDocPath = reloadPath;
        await _openDocument(reloadPath);
      }
    } else if (type == '${widget.studioId}:dirty') {
      widget.onDirtyChanged?.call(msg['dirty'] == true);
    } else if (type == '${widget.studioId}:failed') {
      final errText = msg['error']?.toString() ?? 'Studio reported an error.';
      if (mounted) {
        setState(() => _fileError = errText);
      }
    }
  }

  Future<void> _openDocument(String docPath) async {
    final trimmed = docPath.trim();
    if (trimmed.isEmpty) return;
    _activeDocPath = trimmed;
    if (mounted) {
      setState(() {
        _fileError = null;
        _leaseRequiredFolder = null;
      });
    }
    final auth = await _authPayload();
    await _controller.postWebMessage(
      jsonEncode({
        'type': '${widget.studioId}:open-path',
        'path': trimmed,
        ...auth,
      }),
    );
  }

  Future<void> _grantLeaseAndReopen() async {
    final folder = _leaseRequiredFolder;
    final client = widget.kernelClient;
    final docPath = (_activeDocPath ?? widget.documentPath ?? '').trim();
    if (folder == null || client == null) return;
    final granted = await client.grantFolderLease(folder);
    if (granted && docPath.isNotEmpty) {
      await _openDocument(docPath);
    }
  }

  @override
  void dispose() {
    widget.controller?.detach();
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
        if (_fileError != null)
          Positioned(
            left: 12,
            right: 12,
            top: 10,
            child: Container(
              padding: EdgeInsets.symmetric(
                horizontal: t.space.p14,
                vertical: t.space.p10,
              ),
              decoration: BoxDecoration(
                color: t.colors.surface,
                borderRadius: BorderRadius.circular(t.radii.card),
                border: Border.all(color: t.colors.fault),
              ),
              child: Row(
                spacing: t.space.p10,
                children: [
                  Expanded(
                    child: Text(
                      _fileError!,
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.caption.copyWith(color: t.colors.ink),
                    ),
                  ),
                  if (_leaseRequiredFolder != null)
                    IcButton(
                      label: 'Allow Access & Open',
                      tone: IcButtonTone.primary,
                      size: IcControlSize.sm,
                      onPressed: () => unawaited(_grantLeaseAndReopen()),
                    )
                  else
                    IcButton(
                      label: 'Retry',
                      tone: IcButtonTone.secondary,
                      size: IcControlSize.sm,
                      onPressed: () {
                        final p = (_activeDocPath ?? widget.documentPath ?? '')
                            .trim();
                        if (p.isNotEmpty) unawaited(_openDocument(p));
                      },
                    ),
                  IcButton(
                    label: 'Dismiss',
                    tone: IcButtonTone.ghost,
                    size: IcControlSize.sm,
                    onPressed: () => setState(() {
                      _fileError = null;
                      _leaseRequiredFolder = null;
                    }),
                  ),
                ],
              ),
            ),
          ),
      ],
    );
  }
}
