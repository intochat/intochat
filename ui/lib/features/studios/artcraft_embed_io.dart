import 'dart:async';
import 'dart:convert';
import 'dart:io' show Platform;

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:webview_windows/webview_windows.dart';

import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/features/studios/artcraft_embed_controller.dart';
import 'package:intochat_os_flutter_shell/runtime/errors/friendly_error_formatter.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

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
}) {
  if (!Platform.isMacOS && !Platform.isWindows) {
    return _ArtCraftUnsupportedWebView(studioId: studioId, onReload: onReload);
  }
  return _ArtCraftDesktopEmbed(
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
}

final class _ArtCraftUnsupportedWebView extends StatelessWidget {
  const _ArtCraftUnsupportedWebView({
    required this.studioId,
    required this.onReload,
  });

  final String studioId;
  final VoidCallback onReload;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Center(
      child: Padding(
        padding: EdgeInsets.all(t.space.p24),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          spacing: t.space.p12,
          children: [
            Text(
              'Embedded $studioId WebView is not supported on ${Platform.operatingSystem}',
              style: t.type.h2,
            ),
            Text(
              'Use the Web workspace or macOS/Windows desktop app to open $studioId.',
              style: t.type.bodyMuted,
              textAlign: TextAlign.center,
            ),
            IcButton(label: 'Reload Studio', onPressed: onReload),
          ],
        ),
      ),
    );
  }
}

final class _ArtCraftDesktopEmbed extends StatefulWidget {
  const _ArtCraftDesktopEmbed({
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
  State<_ArtCraftDesktopEmbed> createState() => _ArtCraftDesktopEmbedState();
}

final class _ArtCraftDesktopEmbedState extends State<_ArtCraftDesktopEmbed> {
  final WebviewController? _winController = Platform.isWindows
      ? WebviewController()
      : null;
  StreamSubscription<dynamic>? _winMsgSub;
  MethodChannel? _macChannel;
  bool _ready = Platform.isMacOS;
  String? _error;
  String? _fileError;
  String? _leaseRequiredFolder;
  bool _isLfsPointerError = false;
  bool _pullingLfs = false;
  String? _activeDocPath;

  @override
  void initState() {
    super.initState();
    _activeDocPath = widget.documentPath?.trim();
    widget.controller?.attach(
      completeSaveTarget: _sendSaveTargetPicked,
      completeFsOpen: _sendFsOpenResult,
      openDocumentPath: _openDocument,
      setPlatformViewHidden: _setPlatformViewHidden,
    );
    if (Platform.isWindows) {
      unawaited(_initWindows());
    }
  }

  Future<void> _initWindows() async {
    final ctrl = _winController!;
    try {
      await ctrl.initialize();
      final canvas = mounted
          ? (IcTheme.maybeOf(context)?.colors.canvas ??
                IcPalette.obsidianInk.canvas)
          : IcPalette.obsidianInk.canvas;
      await ctrl.setBackgroundColor(canvas);
      await ctrl.setPopupWindowPolicy(WebviewPopupWindowPolicy.deny);
      _winMsgSub = ctrl.webMessage.listen(
        (raw) => unawaited(_handleWebMessage(raw)),
      );
      await ctrl.loadUrl(widget.embedUrl);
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

  void _onMacPlatformViewCreated(int viewId) {
    final ch = MethodChannel('intochat.os/macos_webview_$viewId');
    _macChannel = ch;
    ch.setMethodCallHandler((call) async {
      if (call.method == 'onWebMessage') {
        await _handleWebMessage(call.arguments);
      } else if (call.method == 'onLoadError' && mounted) {
        setState(() => _error = call.arguments?.toString() ?? 'Load error');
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

  Future<void> _setPlatformViewHidden(bool hidden) async {
    if (!Platform.isMacOS) return;
    await _macChannel?.invokeMethod('setHidden', {'hidden': hidden});
  }

  Future<void> _postWebMessage(String rawJson) async {
    if (Platform.isMacOS) {
      await _macChannel?.invokeMethod('postWebMessage', {'message': rawJson});
    } else {
      await _winController?.postWebMessage(rawJson);
    }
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
    await _postWebMessage(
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
    await _postWebMessage(
      jsonEncode({
        'type': '${widget.studioId}:fs-open-result',
        'reqId': reqId,
        'paths': paths,
        'cancelled': cancelled,
        ...auth,
      }),
    );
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
        await _postWebMessage(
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
            _isLfsPointerError = false;
          });
        }
        widget.onDirtyChanged?.call(false);
      }
    } else if (type == '${widget.studioId}:save-error') {
      final errText =
          msg['message']?.toString() ?? 'Failed to save studio document.';
      final folder = msg['folder']?.toString() ?? '';
      final errorCode = msg['errorCode']?.toString() ?? '';
      if (mounted) {
        setState(() {
          _fileError = errText;
          _leaseRequiredFolder = folder.isNotEmpty ? folder : null;
          _isLfsPointerError = errorCode == 'git_lfs_pointer';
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
      if (mounted) setState(() => _fileError = errText);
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
        _isLfsPointerError = false;
      });
    }
    final auth = await _authPayload();
    await _postWebMessage(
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

  Future<void> _pullLfsAndReopen() async {
    final client = widget.kernelClient;
    final docPath = (_activeDocPath ?? widget.documentPath ?? '').trim();
    if (client == null || docPath.isEmpty || _pullingLfs) return;
    setState(() => _pullingLfs = true);
    try {
      await client.postJson('/api/artcraft/lfs-pull', {
        'brain': client.brainId,
        'path': docPath,
      }, timeout: const Duration(seconds: 90));
      if (!mounted) return;
      setState(() {
        _pullingLfs = false;
        _isLfsPointerError = false;
        _fileError = null;
      });
      await _openDocument(docPath);
    } catch (err) {
      if (!mounted) return;
      final friendly = FriendlyErrorFormatter.format(
        err,
        action: 'pull Git LFS file',
      );
      setState(() {
        _pullingLfs = false;
        _fileError = friendly.summary;
      });
    }
  }

  @override
  void dispose() {
    widget.controller?.detach();
    _macChannel?.setMethodCallHandler(null);
    unawaited(_winMsgSub?.cancel());
    if (_winController != null) {
      unawaited(_winController.dispose());
    }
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
                'Could not initialize ${widget.studioId} WebView',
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
    final webView = Platform.isMacOS
        ? AppKitView(
            viewType: 'intochat.os/macos_webview',
            creationParams: <String, Object>{'url': widget.embedUrl},
            creationParamsCodec: const StandardMessageCodec(),
            onPlatformViewCreated: _onMacPlatformViewCreated,
          )
        : Webview(_winController!);

    return Stack(
      fit: StackFit.expand,
      children: [
        webView,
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
                  else if (_isLfsPointerError)
                    IcButton(
                      label: _pullingLfs ? 'Pulling LFS…' : 'Pull LFS File',
                      tone: IcButtonTone.primary,
                      size: IcControlSize.sm,
                      onPressed: _pullingLfs
                          ? null
                          : () => unawaited(_pullLfsAndReopen()),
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
                      _isLfsPointerError = false;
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
