import 'dart:async';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_app_tile.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/features/studios/artcraft_embed_controller.dart';
import 'package:intochat_os_flutter_shell/features/studios/artcraft_install_stage.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/host_env.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

import 'artcraft_embed_stub.dart'
    if (dart.library.io) 'artcraft_embed_io.dart'
    if (dart.library.js_interop) 'artcraft_embed_web.dart';

/// Real Rust/WASM ArtCraft Studio Viewport (`GridCraft`, `FigCraft`,
/// `EffectCraft`, `PhotoCraft`, `FilmCraft`, etc.) wired to `craft-web-host`.
final class ArtCraftViewportScreen extends StatefulWidget {
  const ArtCraftViewportScreen({
    super.key,
    required this.studioId,
    this.documentPath,
    this.kernelClient,
    this.screenRepository,
    this.windowService,
    this.onClose,
  });

  final String studioId;
  final String? documentPath;
  final KernelClient? kernelClient;
  final ScreenRepository? screenRepository;
  final DesktopWindowService? windowService;
  final VoidCallback? onClose;

  static const Set<String> knownStudios = {
    'gridcraft',
    'figcraft',
    'effectcraft',
    'photocraft',
    'filmcraft',
    'vectorcraft',
    'lightcraft',
    'designcraft',
    'pdfcraft',
    'wordcraft',
    'soundcraft',
    'deckcraft',
    'cadcraft',
    'texturecraft',
    'materialcraft',
    'solidcraft',
    'sculta',
  };

  static bool isStudioApp(String appId) {
    final norm = normalizeStudioId(appId);
    return knownStudios.contains(norm);
  }

  static String normalizeStudioId(String appId) {
    final base = appId.split('?').first.trim().toLowerCase();
    return base.replaceFirst('artcraft.', '');
  }

  @override
  State<ArtCraftViewportScreen> createState() => _ArtCraftViewportScreenState();
}

final class _PickerRequest {
  const _PickerRequest({
    required this.mode,
    this.saveId = '',
    this.reqId = '',
    this.accept = '',
    this.multiple = false,
    this.suggestedName = '',
    this.currentPath = '',
  });
  final String mode; // 'open' | 'save'
  final String saveId;
  final String reqId;
  final String accept;
  final bool multiple;
  final String suggestedName;
  final String currentPath;
}

final class _ArtCraftViewportScreenState extends State<ArtCraftViewportScreen> {
  final ArtCraftEmbedController _embedController = ArtCraftEmbedController();
  late final ArtCraftInstallController _installController;
  StreamSubscription<Map<String, dynamic>>? _workspaceEventsSub;
  int _reloadNonce = 0;
  bool _dirty = false;
  String? _activeDocPath;
  _PickerRequest? _pickerRequest;

  @override
  void initState() {
    super.initState();
    _activeDocPath = widget.documentPath?.trim();
    _installController = ArtCraftInstallController(
      studioId: _studio,
      client: widget.kernelClient,
      onChanged: () {
        if (mounted) setState(() {});
      },
    );
    final client = widget.kernelClient;
    if (client != null) {
      _workspaceEventsSub = client.watchWorkspaceEvents().listen(
        _handleWorkspaceSignal,
        onError: (_) {},
      );
      unawaited(_installController.start());
    }
  }

  @override
  void didUpdateWidget(covariant ArtCraftViewportScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    final nextDoc = widget.documentPath?.trim() ?? '';
    final prevDoc = oldWidget.documentPath?.trim() ?? '';
    if (nextDoc.isNotEmpty && nextDoc != prevDoc && nextDoc != _activeDocPath) {
      _activeDocPath = nextDoc;
      unawaited(_embedController.openDocumentPath(nextDoc));
    }
  }

  void _setPickerRequest(_PickerRequest? next) {
    if (mounted) {
      setState(() => _pickerRequest = next);
    } else {
      _pickerRequest = next;
    }
    unawaited(_embedController.setPlatformViewHidden(next != null));
  }

  @override
  void dispose() {
    unawaited(_embedController.setPlatformViewHidden(false));
    _installController.dispose();
    unawaited(_workspaceEventsSub?.cancel());
    super.dispose();
  }

  void _handleWorkspaceSignal(Map<String, dynamic> event) {
    final req = _pickerRequest;
    if (req == null) return;
    final eventType = event['event']?.toString() ?? '';
    final reqId = event['requestId']?.toString() ?? '';
    final activeId = req.mode == 'save' ? req.saveId : req.reqId;
    if (reqId.isNotEmpty && activeId.isNotEmpty && reqId != activeId) return;

    if (eventType == 'files-selected') {
      final rawFiles = event['files'];
      final paths = <String>[];
      if (rawFiles is List) {
        for (final f in rawFiles) {
          if (f is Map && f['value'] is String) {
            paths.add(f['value'] as String);
          } else if (f is String && f.isNotEmpty) {
            paths.add(f);
          }
        }
      }
      _setPickerRequest(null);
      if (paths.isNotEmpty) {
        if (req.reqId.isNotEmpty) {
          unawaited(_embedController.completeFsOpen(req.reqId, paths));
        } else {
          unawaited(_embedController.openDocumentPath(paths.first));
        }
      }
      return;
    }

    if (eventType == 'save-target-selected') {
      final rawTarget = event['target'];
      final target = rawTarget is Map
          ? rawTarget['value']?.toString() ?? ''
          : rawTarget?.toString() ?? '';
      _setPickerRequest(null);
      if (target.isNotEmpty) {
        unawaited(_embedController.completeSaveTarget(req.saveId, target));
      }
      return;
    }

    if (eventType == 'file-selection-cancelled') {
      _setPickerRequest(null);
      if (req.mode == 'save' && req.saveId.isNotEmpty) {
        unawaited(
          _embedController.completeSaveTarget(
            req.saveId,
            null,
            cancelled: true,
          ),
        );
      } else if (req.reqId.isNotEmpty) {
        unawaited(
          _embedController.completeFsOpen(req.reqId, const [], cancelled: true),
        );
      }
      return;
    }

    if (eventType == 'native-file-dialog-requested') {
      final kind = event['kind']?.toString().toLowerCase() ?? '';
      if (kind == 'save' || req.mode == 'save') {
        final suggested =
            event['suggestedName']?.toString() ?? req.suggestedName;
        unawaited(_runNativeSaveDialog(req.saveId, suggested));
      } else {
        unawaited(
          _runNativeOpenDialog(
            reqId: req.reqId,
            accept: req.accept,
            multiple: req.multiple,
          ),
        );
      }
    }
  }

  String get _studio =>
      ArtCraftViewportScreen.normalizeStudioId(widget.studioId);

  String get _title => _studio[0].toUpperCase() + _studio.substring(1);

  String _docBaseName() {
    final raw = (_activeDocPath ?? widget.documentPath ?? '').trim();
    if (raw.isEmpty) return '';
    final normalized = raw.replaceAll('\\', '/');
    final idx = normalized.lastIndexOf('/');
    return idx >= 0 && idx + 1 < normalized.length
        ? normalized.substring(idx + 1)
        : normalized;
  }

  void _updateWindowTitle() {
    if (kIsWeb) return;
    final svc = widget.windowService ?? DesktopWindowService();
    final doc = _docBaseName();
    final baseTitle = doc.isNotEmpty ? '$doc — $_title' : _title;
    unawaited(svc.setWindowTitle(_dirty ? '• $baseTitle' : baseTitle));
  }

  void _handleDocumentChanged(String path) {
    if (mounted) {
      setState(() => _activeDocPath = path.trim());
    } else {
      _activeDocPath = path.trim();
    }
    _updateWindowTitle();
  }

  void _handlePickSaveTarget(
    String saveId,
    String suggestedName,
    String currentPath,
  ) {
    final repo = widget.screenRepository;
    if (repo == null) {
      unawaited(_runNativeSaveDialog(saveId, suggestedName));
      return;
    }
    final resolvedSaveId = saveId.isNotEmpty
        ? saveId
        : 'save-${DateTime.now().millisecondsSinceEpoch}';
    unawaited(
      repo.dispatch(
        'files',
        UiCommand(
          target: '.',
          signal: 'files.save',
          args: {
            'requestId': resolvedSaveId,
            'suggestedName': suggestedName,
            'callerAppId': _studio,
          },
        ),
      ),
    );
    _setPickerRequest(
      _PickerRequest(
        mode: 'save',
        saveId: resolvedSaveId,
        suggestedName: suggestedName,
        currentPath: currentPath,
      ),
    );
  }

  void _handleRequestFsOpen(String reqId, String accept, bool multiple) {
    final repo = widget.screenRepository;
    if (repo == null) {
      unawaited(
        _runNativeOpenDialog(reqId: reqId, accept: accept, multiple: multiple),
      );
      return;
    }
    final extList = accept
        .split(',')
        .map((e) => e.trim())
        .where((e) => e.startsWith('.'))
        .toList(growable: false);
    final resolvedReqId = reqId.isNotEmpty
        ? reqId
        : 'select-${DateTime.now().millisecondsSinceEpoch}';
    unawaited(
      repo.dispatch(
        'files',
        UiCommand(
          target: '.',
          signal: 'files.select',
          args: {
            'requestId': resolvedReqId,
            'callerAppId': _studio,
            if (extList.isNotEmpty) 'extensions': extList,
            'allowMultiple': multiple,
          },
        ),
      ),
    );
    _setPickerRequest(
      _PickerRequest(
        mode: 'open',
        reqId: resolvedReqId,
        accept: accept,
        multiple: multiple,
        currentPath: _activeDocPath ?? '',
      ),
    );
  }

  Future<void> _ensureLocalFolderLease(String path) async {
    final client = widget.kernelClient;
    if (client == null || path.startsWith('storage://')) return;
    final normalized = path.replaceAll('\\', '/');
    final slash = normalized.lastIndexOf('/');
    if (slash > 0) {
      final folder = path.substring(0, slash);
      await client.grantFolderLease(folder);
    }
  }

  Future<void> _runNativeSaveDialog(String saveId, String suggestedName) async {
    final svc = widget.windowService ?? DesktopWindowService();
    final ext = _defaultExtForStudio(_studio);
    final chosen = await svc.pickSaveFile(
      suggestedName: suggestedName.isNotEmpty ? suggestedName : 'Untitled.$ext',
      defaultExt: ext,
      filterName: '$_title Documents (*.$ext)',
      filterSpec: '*.$ext',
    );
    if (chosen == null || chosen.isEmpty) {
      if (_pickerRequest == null && saveId.isNotEmpty) {
        await _embedController.completeSaveTarget(
          saveId,
          null,
          cancelled: true,
        );
      }
      return;
    }
    await _ensureLocalFolderLease(chosen);
    _setPickerRequest(null);
    await _embedController.completeSaveTarget(saveId, chosen);
  }

  Future<void> _runNativeOpenDialog({
    String reqId = '',
    String accept = '',
    bool multiple = false,
  }) async {
    final svc = widget.windowService ?? DesktopWindowService();
    final ext = _defaultExtForStudio(_studio);
    final acceptedSpecs = accept
        .split(',')
        .map((e) => e.trim().toLowerCase())
        .where((e) => e.startsWith('.') && e.length > 1)
        .map((e) => '*$e')
        .toList(growable: false);
    final filterSpec = acceptedSpecs.isNotEmpty
        ? acceptedSpecs.join(';')
        : '*.$ext';
    final files = await svc.pickFiles(
      filterName: '$_title Files ($filterSpec)',
      filterSpec: filterSpec,
      allowMultiple: multiple,
    );
    if (files.isEmpty) {
      if (_pickerRequest == null && reqId.isNotEmpty) {
        await _embedController.completeFsOpen(reqId, const [], cancelled: true);
      }
      return;
    }
    for (final p in files) {
      await _ensureLocalFolderLease(p);
    }
    final activeReqId = reqId.isNotEmpty
        ? reqId
        : (_pickerRequest?.reqId ?? '');
    _setPickerRequest(null);
    if (activeReqId.isNotEmpty) {
      await _embedController.completeFsOpen(activeReqId, files);
    } else {
      await _embedController.openDocumentPath(files.first);
    }
  }

  static String _defaultExtForStudio(String studio) => switch (studio) {
    'figcraft' => 'figcraft',
    'effectcraft' => 'ecproj',
    'gridcraft' => 'xlsx',
    'pdfcraft' => 'pdf',
    'wordcraft' => 'wordcraft',
    'deckcraft' => 'deckcraft',
    'vectorcraft' => 'vectorcraft',
    'photocraft' => 'photocraft',
    'filmcraft' => 'filmcraft',
    'soundcraft' => 'soundcraft',
    'cadcraft' => 'cadcraft',
    'lightcraft' => 'lcproj',
    'designcraft' => 'dcproj',
    'texturecraft' => 'tcproj',
    'materialcraft' => 'mcproj',
    'solidcraft' => 'glb',
    'sculta' => 'sculta',
    _ => studio,
  };

  String _buildEmbedUrl(IcThemeData t) {
    final base = IntoChatOSHostEnv.resolveBaseUri().toString().replaceAll(
      RegExp(r'/+$'),
      '',
    );
    final query = <String, String>{
      'theme': t.brightness == Brightness.dark ? 'dark' : 'light',
      if (widget.kernelClient?.displayName?.isNotEmpty == true)
        'author': widget.kernelClient!.displayName!,
      if (widget.kernelClient?.brainId.isNotEmpty == true)
        'brain': widget.kernelClient!.brainId,
      if (widget.documentPath != null && widget.documentPath!.trim().isNotEmpty)
        'doc': widget.documentPath!.trim(),
    };
    return Uri.parse('$base/artcraft/$_studio/host.html')
        .replace(queryParameters: query)
        .toString();
  }

  void _handleDirtyChanged(bool dirty) {
    if (_dirty == dirty) return;
    if (mounted) {
      setState(() => _dirty = dirty);
    } else {
      _dirty = dirty;
    }
    _updateWindowTitle();
    if (!kIsWeb) {
      final svc = widget.windowService ?? DesktopWindowService();
      unawaited(svc.setWindowDirty(dirty));
    }
  }

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final embedUrl = _buildEmbedUrl(t);
    final baseViewport = _installController.bundleReady
        ? KeyedSubtree(
            key: ValueKey('artcraft:$_studio:$_reloadNonce'),
            child: buildArtCraftEmbed(
              studioId: _studio,
              embedUrl: embedUrl,
              documentPath: _activeDocPath ?? widget.documentPath,
              kernelClient: widget.kernelClient,
              controller: _embedController,
              onDirtyChanged: _handleDirtyChanged,
              onDocumentChanged: _handleDocumentChanged,
              onPickSaveTarget: _handlePickSaveTarget,
              onRequestFsOpen: _handleRequestFsOpen,
              onReload: () => setState(() => _reloadNonce++),
            ),
          )
        : ArtCraftInstallStage(
            studioId: _studio,
            title: _title,
            status: _installController.status,
            checking: _installController.checking,
            onRetry: () => unawaited(_installController.start()),
          );
    final viewport = Stack(
      fit: StackFit.expand,
      children: [
        baseViewport,
        if (_pickerRequest != null && widget.screenRepository != null)
          ColoredBox(
            color: const Color(0x99000000),
            child: Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(
                  maxWidth: 960,
                  maxHeight: 640,
                ),
                child: ClipRRect(
                  borderRadius: BorderRadius.circular(t.radii.card),
                  child: DecoratedBox(
                    decoration: BoxDecoration(
                      color: t.colors.canvas,
                      border: Border.all(color: t.colors.border),
                      borderRadius: BorderRadius.circular(t.radii.card),
                    ),
                    child: NeuronWindowScreen(
                      appId: 'files',
                      repository: widget.screenRepository!,
                    ),
                  ),
                ),
              ),
            ),
          ),
      ],
    );
    // Zero duplicate 44px inner titlebar on native desktop (!kIsWeb).
    final showInnerHeader = kIsWeb && widget.onClose != null;
    if (!showInnerHeader) {
      return ColoredBox(color: t.colors.canvas, child: viewport);
    }
    return ColoredBox(
      color: t.colors.canvas,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Container(
            height: 44,
            padding: EdgeInsets.symmetric(horizontal: t.space.p14),
            decoration: BoxDecoration(
              color: t.colors.rail,
              border: Border(bottom: BorderSide(color: t.colors.border)),
            ),
            child: Row(
              spacing: t.space.p10,
              children: [
                IcAppTile(
                  brandAsset: 'assets/brands/artcraft/$_studio.png',
                  icon: 'layers',
                  size: 24,
                ),
                Text(_dirty ? '• $_title' : _title, style: t.type.h3),
                if (widget.documentPath != null &&
                    widget.documentPath!.isNotEmpty)
                  Expanded(
                    child: Text(
                      widget.documentPath!,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: t.type.caption,
                    ),
                  )
                else
                  const Spacer(),
                IcIconButton(
                  icon: 'refresh-cw',
                  tooltip: 'Reload studio',
                  size: 28,
                  onPressed: () => setState(() => _reloadNonce++),
                ),
                IcIconButton(
                  icon: 'x',
                  tooltip: 'Close',
                  size: 28,
                  onPressed: widget.onClose,
                ),
              ],
            ),
          ),
          Expanded(child: viewport),
        ],
      ),
    );
  }
}
