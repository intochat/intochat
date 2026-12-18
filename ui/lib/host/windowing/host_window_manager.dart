import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../../workspace/app_surface_factory.dart';
import 'host_window_process_stub.dart'
    if (dart.library.io) 'host_window_process_io.dart'
    as process_spawn;

/// Channel shared between Flutter and the native macOS/Windows/Linux runner.
const MethodChannel kHostShellChannel = MethodChannel('intochat.os/host_shell');

/// Metadata for a native OS window or docked split-pane managed by
/// [HostWindowManager].
@immutable
class HostWindowSpec {
  const HostWindowSpec({
    required this.windowId,
    required this.appId,
    required this.title,
    required this.viewportUri,
    this.isSplitPane = false,
  });

  final String windowId;
  final String appId;
  final String title;
  final String viewportUri;
  final bool isSplitPane;
}

/// Platform backend interface for opening, focusing, and closing native OS
/// windows in `HostOsShellMode`.
abstract interface class HostWindowBackend {
  Future<bool> openNativeWindow({
    required String appId,
    required String title,
    required String viewportUri,
  });

  Future<bool> focusNativeWindow(String appId);

  Future<void> closeNativeWindow(String appId);
}

/// Default backend that invokes `MethodChannel('intochat.os/host_shell')` and
/// falls back to spawning a secondary process (`--into-window-app=<appId>`)
/// attaching to the same running `IntoChat.OS.Kernel`.
class MethodChannelHostWindowBackend implements HostWindowBackend {
  const MethodChannelHostWindowBackend({
    this.channel = kHostShellChannel,
    this.allowProcessFallback = true,
  });

  final MethodChannel channel;
  final bool allowProcessFallback;

  @override
  Future<bool> openNativeWindow({
    required String appId,
    required String title,
    required String viewportUri,
  }) async {
    try {
      final result = await channel.invokeMethod<bool>('openNativeWindow', {
        'appId': appId,
        'title': title,
        'uri': viewportUri,
      });
      if (result == true) return true;
    } on MissingPluginException {
      // Fall through to detached process fallback when runner plugin is absent.
    } on PlatformException {
      // Fall through to detached process fallback on platform error.
    }
    if (!allowProcessFallback || kIsWeb) return false;
    return process_spawn.spawnSecondaryWindowProcess(
      appId: appId,
      title: title,
      viewportUri: viewportUri,
    );
  }

  @override
  Future<bool> focusNativeWindow(String appId) async {
    try {
      final result = await channel.invokeMethod<bool>('focusNativeWindow', {
        'appId': appId,
      });
      return result == true;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  @override
  Future<void> closeNativeWindow(String appId) async {
    try {
      await channel.invokeMethod<void>('closeNativeWindow', {'appId': appId});
    } on MissingPluginException {
      // No-op when runner channel is not registered.
    } on PlatformException {
      // No-op on platform error.
    }
  }
}

/// Manages native OS windows and the optional right Workspace Split-Pane in
/// `HostOsShellMode`.
///
/// Watches `BrainSessionController.projection?.windows` and receives
/// `ShellActivationRouter` open/focus requests so both user shortcuts (`⌘K`,
/// `⌘⇧N`, `⌘,`) and Ino / MCP (`IWorkspace.OpenWindow(...)`) spawn real native
/// OS windows or lightweight split-pane previews.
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
  HostWindowSpec? _splitPaneWindow;
  int _nextWindowSeq = 0;

  /// When `false` (the default), the initial projection on startup records
  /// previously persisted window IDs without spawning native OS windows so
  /// IntoChat opens cleanly into Chat only.
  bool get restorePreviousWindowsOnStartup => _restorePreviousWindowsOnStartup;

  set restorePreviousWindowsOnStartup(bool value) {
    if (_restorePreviousWindowsOnStartup == value) return;
    _restorePreviousWindowsOnStartup = value;
    notifyListeners();
  }

  /// All currently tracked secondary native OS windows, keyed by normalized appId.
  Map<String, HostWindowSpec> get openNativeWindows =>
      Map.unmodifiable(_openNativeWindows);

  /// Active right-hand split-pane inside [HostChatFirstShell], or `null`.
  HostWindowSpec? get splitPaneWindow => _splitPaneWindow;

  bool get hasSplitPane => _splitPaneWindow != null;

  /// Normalizes `app.figcraft` -> `figcraft`.
  static String normalizeAppId(String appId) {
    final lower = appId.trim().toLowerCase();
    return lower.startsWith('app.') ? lower.substring('app.'.length) : lower;
  }

  /// True for lightweight `screen.dynamic/*` mini-apps that can preview in the
  /// right split-pane before popping out to a dedicated native window.
  static bool isLightweightSplitApp(String appId) {
    final norm = normalizeAppId(appId);
    return norm.startsWith('screen.dynamic/') || norm == 'notes';
  }

  /// True for primary chat apps that live in the main [HostChatFirstShell].
  static bool isPrimaryChatApp(String appId) {
    final norm = normalizeAppId(appId);
    return norm == 'ino' || norm == 'chat' || norm == 'friends';
  }

  /// Plain-human window title for any built-in or dynamic app.
  static String plainHumanTitleFor(String appId) {
    final norm = normalizeAppId(appId);
    return switch (norm) {
      'ino' || 'chat' => 'Chat',
      'friends' => 'People & Friends',
      'figcraft' => 'FigCraft',
      'filmcraft' => 'FilmCraft',
      'photocraft' => 'PhotoCraft',
      'artcraft' => 'ArtCraft',
      'codebase' => 'Codebase',
      'files' => 'Files',
      'media' => 'Media Gallery',
      'settings' => 'Settings',
      'marketplace' => 'Knowledge Packs',
      'vault' => 'Secret Vault',
      'creator' => 'Skill Builder',
      'notes' || 'rec' => 'Notes & Recorder',
      'browser' => 'Browser',
      'swarm' => 'Swarm',
      _ when norm.startsWith('screen.dynamic/') => _titleCase(
        norm.substring('screen.dynamic/'.length),
      ),
      _ => _titleCase(norm),
    };
  }

  static String _titleCase(String raw) {
    final parts = raw
        .replaceAll('_', ' ')
        .replaceAll('-', ' ')
        .split(' ')
        .where((p) => p.isNotEmpty);
    return parts.map((p) => '${p[0].toUpperCase()}${p.substring(1)}').join(' ');
  }

  /// Finds an already-open native window or split-pane for [appId].
  HostWindowSpec? findOpenWindow(String appId) {
    final norm = normalizeAppId(appId);
    if (_splitPaneWindow != null &&
        normalizeAppId(_splitPaneWindow!.appId) == norm) {
      return _splitPaneWindow;
    }
    return _openNativeWindows[norm];
  }

  /// Opens [appId] in a native OS window (or the right split-pane for
  /// lightweight `screen.dynamic/*` apps when [preferSplitPane] is true).
  Future<HostWindowSpec> openOrFocusApp({
    required String appId,
    String? title,
    String? viewportUri,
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
      final spec = HostWindowSpec(
        windowId: 'split:$norm:${++_nextWindowSeq}',
        appId: norm,
        title: resolvedTitle,
        viewportUri: resolvedUri,
        isSplitPane: true,
      );
      _splitPaneWindow = spec;
      notifyListeners();
      return spec;
    }

    final existing = _openNativeWindows[norm];
    if (existing != null && !forceNativeWindow) {
      await _backend.focusNativeWindow(norm);
      return existing;
    }

    final spec = HostWindowSpec(
      windowId: 'native:$norm:${++_nextWindowSeq}',
      appId: norm,
      title: resolvedTitle,
      viewportUri: resolvedUri,
    );
    _openNativeWindows[norm] = spec;
    notifyListeners();
    await _backend.openNativeWindow(
      appId: norm,
      title: resolvedTitle,
      viewportUri: resolvedUri,
    );
    return spec;
  }

  /// Opens a brand-new native Chat window (`⌘⇧N` / `Ctrl+Shift+N`).
  Future<HostWindowSpec> openNewChatWindow() =>
      openOrFocusApp(appId: 'chat', title: 'Chat', forceNativeWindow: true);

  /// Promotes the current split-pane into a real native OS window and closes
  /// the split-pane.
  Future<HostWindowSpec?> popOutSplitPane() async {
    final current = _splitPaneWindow;
    if (current == null) return null;
    _splitPaneWindow = null;
    notifyListeners();
    return openOrFocusApp(
      appId: current.appId,
      title: current.title,
      viewportUri: current.viewportUri,
      forceNativeWindow: true,
    );
  }

  /// Toggles the right split-pane (`⌘\` / `Ctrl+\`).
  void toggleSplitPane({HostWindowSpec? defaultSpec}) {
    if (_splitPaneWindow != null) {
      _splitPaneWindow = null;
    } else if (defaultSpec != null) {
      _splitPaneWindow = defaultSpec;
    }
    notifyListeners();
  }

  void closeSplitPane() {
    if (_splitPaneWindow == null) return;
    _splitPaneWindow = null;
    notifyListeners();
  }

  /// Closes a tracked native window.
  Future<void> closeNativeWindow(String appId) async {
    final norm = normalizeAppId(appId);
    _openNativeWindows.remove(norm);
    notifyListeners();
    await _backend.closeNativeWindow(norm);
  }

  /// Watches `BrainSessionController.projection?.windows` and spawns native OS
  /// windows (or split-pane previews) for any newly projected non-chat windows
  /// opened by Ino or MCP (`IWorkspace.OpenWindow(...)`).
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
      if (_syncedProjectionIds.contains(win.id)) continue;
      _syncedProjectionIds.add(win.id);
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
