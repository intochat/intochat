import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../workspace/app_surface_factory.dart';
import 'host_window_process_stub.dart'
    if (dart.library.io) 'host_window_process_io.dart'
    as process_spawn;

part 'host_window_manager_models.dart';

class HostWindowManager extends ChangeNotifier {
  HostWindowManager({
    HostWindowBackend? backend,
    this.brainId = 'local',
    this.splitPaneMinWidth = 1200,
    bool restorePreviousWindowsOnStartup = false,
  }) : _backend = backend ?? const MethodChannelHostWindowBackend() {
    _restorePreviousWindowsOnStartup = restorePreviousWindowsOnStartup;
  }

  final HostWindowBackend _backend;
  final String brainId;
  final double splitPaneMinWidth;

  late bool _restorePreviousWindowsOnStartup;
  bool _initialProjectionSynced = false;
  final Map<String, HostWindowSpec> _openNativeWindows = {};
  final Set<String> _syncedProjectionIds = {};
  final Set<String> _readyWebBridges = {};
  final Map<String, String> _pendingWebDocuments = {};
  HostWindowSpec? _splitPaneWindow;
  int _nextWindowSeq = 0;

  bool get restorePreviousWindowsOnStartup => _restorePreviousWindowsOnStartup;

  set restorePreviousWindowsOnStartup(bool value) {
    if (_restorePreviousWindowsOnStartup == value) return;
    _restorePreviousWindowsOnStartup = value;
    notifyListeners();
  }

  Map<String, HostWindowSpec> get openNativeWindows =>
      Map.unmodifiable(_openNativeWindows);

  HostWindowSpec? get splitPaneWindow => _splitPaneWindow;

  bool get hasSplitPane => _splitPaneWindow != null;

  bool isWebBridgeReady(String windowId) => _readyWebBridges.contains(windowId);

  String? pendingDocumentFor(String windowId) => _pendingWebDocuments[windowId];

  String? consumePendingDocument(String windowId) =>
      _pendingWebDocuments.remove(windowId);

  void markWebBridgeReady(String windowId) {
    final added = _readyWebBridges.add(windowId);
    final hasPending = _pendingWebDocuments.containsKey(windowId);
    if (added || hasPending) {
      notifyListeners();
    }
  }

  void _clearWindowBridgeState(String? windowId) {
    if (windowId == null) return;
    _readyWebBridges.remove(windowId);
    _pendingWebDocuments.remove(windowId);
  }

  static String normalizeAppId(String appId) {
    final lower = appId.trim().toLowerCase();
    return lower.startsWith('app.') ? lower.substring('app.'.length) : lower;
  }

  static bool isLightweightSplitApp(String appId) {
    final norm = normalizeAppId(appId);
    return norm.startsWith('screen.dynamic/') ||
        norm == 'notes' ||
        _builtInSplitStudios.contains(norm);
  }

  static bool isPrimaryChatApp(String appId) {
    final norm = normalizeAppId(appId);
    return norm == 'ino' || norm == 'chat' || norm == 'friends';
  }

  static String plainHumanTitleFor(String appId) {
    final norm = normalizeAppId(appId);
    if (_knownHumanTitles[norm] case final known?) return known;
    if (norm.startsWith('screen.dynamic/')) {
      return _titleCase(norm.substring('screen.dynamic/'.length));
    }
    return _titleCase(norm);
  }

  static String _titleCase(String raw) {
    final parts = raw
        .replaceAll('_', ' ')
        .replaceAll('-', ' ')
        .split(' ')
        .where((p) => p.isNotEmpty);
    return parts.map((p) => '${p[0].toUpperCase()}${p.substring(1)}').join(' ');
  }

  static ParsedWindowOpenIntent? parseWindowOpenUri(
    String rawUri, {
    required String brainId,
  }) => ParsedWindowOpenIntent.tryParse(rawUri, brainId: brainId);

  HostWindowSpec? findOpenWindow(String appId) {
    final norm = normalizeAppId(appId);
    if (_splitPaneWindow != null &&
        normalizeAppId(_splitPaneWindow!.appId) == norm) {
      return _splitPaneWindow;
    }
    return _openNativeWindows[norm];
  }

  Future<HostWindowSpec?> openWindowOpenUri(
    String rawUri, {
    bool preferSplitPane = false,
    VoidCallback? onFocusPrimaryChat,
  }) async {
    final intent = parseWindowOpenUri(rawUri, brainId: brainId);
    if (intent == null) return null;
    if (isPrimaryChatApp(intent.appId)) {
      onFocusPrimaryChat?.call();
      return null;
    }
    return openOrFocusApp(
      appId: intent.appId,
      viewportUri: intent.viewportUri,
      activeDocument: intent.doc,
      preferSplitPane: preferSplitPane,
    );
  }

  Future<HostWindowSpec> openOrFocusApp({
    required String appId,
    String? title,
    String? viewportUri,
    String? activeDocument,
    bool forceNativeWindow = false,
    bool preferSplitPane = false,
  }) async {
    final norm = normalizeAppId(appId);
    final resolvedTitle = (title != null && title.trim().isNotEmpty)
        ? title.trim()
        : plainHumanTitleFor(norm);
    final resolvedUri = (viewportUri != null && viewportUri.trim().isNotEmpty)
        ? viewportUri.trim()
        : AppSurfaceFactory.defaultViewportUriFor(norm, brainId: brainId);

    if (preferSplitPane && !forceNativeWindow && isLightweightSplitApp(norm)) {
      return _openSplitPane(
        norm,
        resolvedTitle,
        resolvedUri,
        activeDocument: activeDocument,
      );
    }
    return _openOrFocusNative(
      norm,
      resolvedTitle,
      resolvedUri,
      forceNativeWindow: forceNativeWindow,
      activeDocument: activeDocument,
    );
  }

  HostWindowSpec _openSplitPane(
    String norm,
    String resolvedTitle,
    String resolvedUri, {
    String? activeDocument,
  }) {
    _clearWindowBridgeState(_splitPaneWindow?.windowId);
    final spec = HostWindowSpec(
      windowId: 'split:$norm:${++_nextWindowSeq}',
      appId: norm,
      title: resolvedTitle,
      viewportUri: resolvedUri,
      isSplitPane: true,
      activeDocument: activeDocument,
    );
    if (activeDocument != null && activeDocument.trim().isNotEmpty) {
      _pendingWebDocuments[spec.windowId] = activeDocument.trim();
    }
    _splitPaneWindow = spec;
    notifyListeners();
    return spec;
  }

  Future<HostWindowSpec> _openOrFocusNative(
    String norm,
    String resolvedTitle,
    String resolvedUri, {
    required bool forceNativeWindow,
    String? activeDocument,
  }) async {
    final existing = _openNativeWindows[norm];
    if (existing != null && !forceNativeWindow) {
      return _reuseOrRetargetNative(
        norm,
        existing,
        resolvedTitle,
        resolvedUri,
        activeDocument,
      );
    }
    _clearWindowBridgeState(existing?.windowId);
    final spec = HostWindowSpec(
      windowId: 'native:$norm:${++_nextWindowSeq}',
      appId: norm,
      title: resolvedTitle,
      viewportUri: resolvedUri,
      activeDocument: activeDocument,
    );
    if (activeDocument != null && activeDocument.trim().isNotEmpty) {
      _pendingWebDocuments[spec.windowId] = activeDocument.trim();
    }
    _openNativeWindows[norm] = spec;
    notifyListeners();
    await _backend.openNativeWindow(
      appId: norm,
      title: resolvedTitle,
      viewportUri: resolvedUri,
    );
    return spec;
  }

  Future<HostWindowSpec> _reuseOrRetargetNative(
    String norm,
    HostWindowSpec existing,
    String resolvedTitle,
    String resolvedUri,
    String? activeDocument,
  ) async {
    if (activeDocument == null || existing.activeDocument == activeDocument) {
      await _backend.focusNativeWindow(norm);
      return existing;
    }
    final updated = HostWindowSpec(
      windowId: existing.windowId,
      appId: existing.appId,
      title: resolvedTitle,
      viewportUri: resolvedUri,
      activeDocument: activeDocument,
    );
    _openNativeWindows[norm] = updated;
    if (!isWebBridgeReady(existing.windowId)) {
      _pendingWebDocuments[existing.windowId] = activeDocument.trim();
    } else {
      await _backend.openNativeWindow(
        appId: norm,
        title: resolvedTitle,
        viewportUri: resolvedUri,
      );
    }
    notifyListeners();
    await _backend.focusNativeWindow(norm);
    return updated;
  }

  Future<HostWindowSpec> openNewChatWindow() =>
      openOrFocusApp(appId: 'chat', title: 'Chat', forceNativeWindow: true);

  Future<HostWindowSpec?> popOutSplitPane() async {
    final current = _splitPaneWindow;
    if (current == null) return null;
    _clearWindowBridgeState(current.windowId);
    _splitPaneWindow = null;
    notifyListeners();
    return openOrFocusApp(
      appId: current.appId,
      title: current.title,
      viewportUri: current.viewportUri,
      activeDocument: current.activeDocument,
      forceNativeWindow: true,
    );
  }

  void toggleSplitPane({HostWindowSpec? defaultSpec}) {
    if (_splitPaneWindow != null) {
      _clearWindowBridgeState(_splitPaneWindow?.windowId);
      _splitPaneWindow = null;
    } else if (defaultSpec != null) {
      _splitPaneWindow = defaultSpec;
    }
    notifyListeners();
  }

  void closeSplitPane() {
    if (_splitPaneWindow == null) return;
    _clearWindowBridgeState(_splitPaneWindow?.windowId);
    _splitPaneWindow = null;
    notifyListeners();
  }

  Future<void> closeNativeWindow(String appId) async {
    final norm = normalizeAppId(appId);
    final removed = _openNativeWindows.remove(norm);
    _clearWindowBridgeState(removed?.windowId);
    notifyListeners();
    await _backend.closeNativeWindow(norm);
  }

  Future<void> syncFromProjection(
    DesktopShellProjection? projection, {
    bool allowSplitPane = true,
  }) async {
    if (projection == null) return;
    if (!_initialProjectionSynced) {
      _initialProjectionSynced = true;
      if (!_restorePreviousWindowsOnStartup) {
        for (final win in projection.windows) {
          _syncedProjectionIds.add(win.id);
        }
        return;
      }
    }
    for (final win in projection.windows) {
      if (!_syncedProjectionIds.add(win.id)) continue;
      if (isPrimaryChatApp(win.appId)) continue;
      await openOrFocusApp(
        appId: win.appId,
        title: win.title,
        viewportUri: win.viewportUri,
        preferSplitPane: allowSplitPane && isLightweightSplitApp(win.appId),
      );
    }
  }
}
