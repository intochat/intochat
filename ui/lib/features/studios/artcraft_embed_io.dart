import 'dart:async';
import 'dart:convert';

import 'package:flutter/widgets.dart';
import 'package:webview_windows/webview_windows.dart';

import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_error_banner.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_error_boundary_card.dart';
import 'package:intochat_os_flutter_shell/runtime/errors/friendly_error_formatter.dart';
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
  FriendlyError? _error;
  FriendlyError? _fileError;
  String? _leaseRequiredFolder;
  String? _activeDocPath;

  @override
  void initState() {
    super.initState();
    _activeDocPath = widget.documentPath?.trim();
    unawaited(_init());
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
      setState(
        () => _error = FriendlyErrorFormatter.format(
          err,
          action: 'start ${widget.studioId}',
          nothingChanged: false,
        ),
      );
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
      if (mounted && !_wasmReady) {
        setState(() => _wasmReady = true);
      }
      if (docPath.isNotEmpty && client != null) {
        await _openDocument(docPath);
      }
    } else if (type == '${widget.studioId}:reload') {
      final reloadPath = (msg['path']?.toString() ?? docPath).trim();
      if (reloadPath.isNotEmpty && client != null) {
        _activeDocPath = reloadPath;
        await _openDocument(reloadPath);
      }
    } else if (type == '${widget.studioId}:save') {
      final b64 = msg['base64']?.toString() ?? '';
      final saveId = msg['id']?.toString() ?? '';
      final rpcId = msg['rpcId']?.toString() ?? '';
      final saveAs = msg['saveAs'] == true;
      final targetPath = (msg['targetPath']?.toString() ?? docPath).trim();
      if (targetPath.isNotEmpty && client != null && b64.isNotEmpty) {
        try {
          final bytes = base64Decode(b64);
          final saved = await client.writeLeasedFileBytesAtomic(
            studioId: widget.studioId,
            documentPath: targetPath,
            bytes: bytes,
            saveId: saveId,
            saveAs: saveAs,
          );
          _activeDocPath = targetPath;
          if (mounted) {
            setState(() {
              _fileError = null;
              _leaseRequiredFolder = null;
            });
          }
          await _controller.postWebMessage(
            jsonEncode({
              'type': '${widget.studioId}:saved',
              'id': saveId,
              'rpcId': rpcId,
              'ok': true,
              'result': saved,
            }),
          );
          widget.onDirtyChanged?.call(false);
        } catch (err) {
          _recordFileError(err);
          await _controller.postWebMessage(
            jsonEncode({
              'type': '${widget.studioId}:saved',
              'id': saveId,
              'rpcId': rpcId,
              'ok': false,
              'error': err.toString(),
            }),
          );
        }
      }
    } else if (type == '${widget.studioId}:dirty') {
      widget.onDirtyChanged?.call(msg['dirty'] == true);
    } else if (type == '${widget.studioId}:failed') {
      final errText = msg['error']?.toString() ?? 'Studio reported an error.';
      if (mounted) {
        setState(
          () => _fileError = FriendlyErrorFormatter.format(
            errText,
            action: 'complete that studio action',
            nothingChanged: false,
          ),
        );
      }
    }
  }

  Future<void> _openDocument(String docPath) async {
    final client = widget.kernelClient;
    if (client == null || docPath.isEmpty) return;
    try {
      final bytes = await client.readLeasedFileBytes(
        studioId: widget.studioId,
        documentPath: docPath,
      );
      final normalized = docPath.replaceAll('\\', '/');
      final name = normalized.contains('/')
          ? normalized.substring(normalized.lastIndexOf('/') + 1)
          : normalized;
      if (mounted) {
        setState(() {
          _fileError = null;
          _leaseRequiredFolder = null;
        });
      }
      await _controller.postWebMessage(
        jsonEncode({
          'type': '${widget.studioId}:open',
          'name': name,
          'path': docPath,
          'base64': base64Encode(bytes),
        }),
      );
    } catch (err) {
      _recordFileError(err);
    }
  }

  void _recordFileError(Object err) {
    if (!mounted) return;
    if (err is LeasedFileException) {
      setState(() {
        _fileError = FriendlyErrorFormatter.format(
          err.message,
          action: 'access that document',
          nothingChanged: false,
        );
        _leaseRequiredFolder = err.leaseFolder;
      });
    } else {
      setState(() {
        _fileError = FriendlyErrorFormatter.format(
          err,
          action: 'access that document',
          nothingChanged: false,
        );
        _leaseRequiredFolder = null;
      });
    }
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
    unawaited(_webMsgSub?.cancel());
    unawaited(_controller.dispose());
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    if (_error != null) {
      return IcErrorBoundaryCard(
        title: 'Could not open ${widget.studioId}',
        summary: _error!.summary,
        technicalDetails: _error!.technicalDetails,
        statusCode: _error!.statusCode,
        retryLabel: 'Reload studio',
        onRetry: widget.onReload,
      );
    }
    if (!_ready) {
      return Center(
        child: IcStatusPill(
          label: 'Loading ${widget.studioId}…',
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
            child: _leaseRequiredFolder != null
                ? Container(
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
                            _fileError!.summary,
                            maxLines: 2,
                            overflow: TextOverflow.ellipsis,
                            style: t.type.caption.copyWith(color: t.colors.ink),
                          ),
                        ),
                        IcButton(
                          label: 'Allow Access & Open',
                          tone: IcButtonTone.primary,
                          size: IcControlSize.sm,
                          onPressed: () => unawaited(_grantLeaseAndReopen()),
                        ),
                        IcButton(
                          label: 'Details',
                          tone: IcButtonTone.ghost,
                          size: IcControlSize.sm,
                          onPressed: () => unawaited(
                            showIcErrorDiagnosticsDialog(
                              context,
                              summary: _fileError!.summary,
                              technicalDetails: _fileError!.technicalDetails,
                              statusCode: _fileError!.statusCode,
                            ),
                          ),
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
                  )
                : IcErrorBanner(
                    summary: _fileError!.summary,
                    technicalDetails: _fileError!.technicalDetails,
                    statusCode: _fileError!.statusCode,
                    retryable: _fileError!.retryable,
                    onRetry: () {
                      final p = (_activeDocPath ?? widget.documentPath ?? '')
                          .trim();
                      if (p.isNotEmpty) unawaited(_openDocument(p));
                    },
                    onDismiss: () => setState(() {
                      _fileError = null;
                      _leaseRequiredFolder = null;
                    }),
                  ),
          ),
        Positioned(
          right: 12,
          bottom: 10,
          child: IgnorePointer(
            child: IcStatusPill(
              label: _wasmReady
                  ? 'Ready · Direct save'
                  : 'Preparing ${widget.studioId}…',
              tone: _wasmReady ? IcStatusTone.done : IcStatusTone.thinking,
            ),
          ),
        ),
      ],
    );
  }
}
