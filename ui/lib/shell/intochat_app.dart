import 'dart:async';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/features/studios/artcraft_viewport_screen.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/runtime/media/call_media_controller.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/host_env.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';
import 'package:intochat_os_flutter_shell/runtime/window/window_spec.dart';
import 'package:intochat_os_flutter_shell/shell/companion_stage_bridge.dart';
import 'package:intochat_os_flutter_shell/shell/floating_companion_screen.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/shell/surface_host.dart';
import 'package:intochat_os_flutter_shell/shell/tray_flyout_screen.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

final class IntoChatApp extends StatefulWidget {
  const IntoChatApp({
    super.key,
    this.kernelClient,
    this.windowService,
    this.themeController,
    this.isCompanionOrbOverride,
    this.isConsoleOverride,
    this.isTrayOverride,
    this.windowAppOverride,
  });

  final KernelClient? kernelClient;
  final DesktopWindowService? windowService;
  final IcThemeController? themeController;
  final bool? isCompanionOrbOverride;
  final bool? isConsoleOverride;
  final bool? isTrayOverride;
  final String? windowAppOverride;

  @override
  State<IntoChatApp> createState() => _IntoChatAppState();
}

final class _IntoChatAppState extends State<IntoChatApp> {
  late final KernelClient _client;
  late final DesktopWindowService _windows;
  late final IcThemeController _themeController;
  late final KernelScreenRepository _screenRepo;
  late final CallMediaController _callMedia;
  final ScreenWindowCatalog _windowCatalog = ScreenWindowCatalog();
  List<DesktopAppTile> _desktopTiles = const [];
  DockedSurface? _dockedSurface;
  DockedSurface? _sheetSurface;
  bool _consoleOpen = false;
  bool _orbVisible = false;
  bool _onboardingActive = false;
  String _activeMascot = 'ino';
  StreamSubscription<Map<String, dynamic>>? _workspaceEventsSub;
  final ValueNotifier<bool> _orbDockedLocally = ValueNotifier<bool>(true);
  Timer? _dockFallbackTimer;
  Timer? _stepOutDelayTimer;
  Offset? _lastStageAnchor;
  double? _lastStageHaloSize;
  bool _lastStageReducedMotion = false;
  bool _orbActuallyFloating = false;
  String? _lastStageKey;
  String? _lastStageMascot;

  bool get _isOrb =>
      widget.isCompanionOrbOverride ?? IntoChatOSHostEnv.isCompanionOrbWindow;
  bool get _isConsole =>
      widget.isConsoleOverride ?? IntoChatOSHostEnv.isStandaloneConsoleWindow;
  bool get _isTray =>
      widget.isTrayOverride ?? IntoChatOSHostEnv.isTrayFlyoutWindow;
  String? get _windowApp =>
      widget.windowAppOverride ?? IntoChatOSHostEnv.windowApp;

  @override
  void initState() {
    super.initState();
    _client =
        widget.kernelClient ??
        KernelClient(
          baseUri: IntoChatOSHostEnv.resolveBaseUri(),
          presenceToken: IntoChatOSHostEnv.resolvePresenceToken(),
        );
    _windows = widget.windowService ?? DesktopWindowService();
    _themeController = widget.themeController ?? IcThemeController();
    _screenRepo = KernelScreenRepository(_client);
    _callMedia = CallMediaController(client: _client);

    _windows.listenHostCommands(_handleHostCommand);
    _windows.listenCompanionDocked(_handleCompanionOrbDocked);
    if (!_isOrb) {
      unawaited(_bootstrapSession());
      if (_windowApp?.trim().toLowerCase() == 'calls') {
        unawaited(_callMedia.syncDevicesToCallsScreen());
      }
    }
  }

  Future<void> _bootstrapSession() async {
    await _client.authenticateLocalPresence();
    final projection = await _client.fetchDesktopProjection();
    if (projection.windowSpecs.isNotEmpty) {
      _windowCatalog.updateAll(projection.windowSpecs);
    }
    if (mounted && projection.tiles.isNotEmpty) {
      setState(() => _desktopTiles = projection.tiles);
    }
    _activeMascot = projection.companionMascotId;
    if (mounted && _windowApp == null && !_isOrb && !_isConsole && !_isTray) {
      _workspaceEventsSub ??= _client.watchWorkspaceEvents().listen(
        _handleWorkspaceEvent,
        onError: (_) {},
      );
      if (projection.onboardingRequired) {
        setState(() => _onboardingActive = true);
        unawaited(_windows.prewarmCompanionOrb(mascot: _activeMascot));
      } else {
        _orbVisible = projection.companionOrbEnabled;
        if (_orbVisible) {
          unawaited(_windows.setMascot(_activeMascot));
          unawaited(_windows.setCompanionOrbVisible(true));
        }
      }
    }
  }

  Future<void> _completeOnboarding() async {
    if (mounted && _onboardingActive) {
      setState(() => _onboardingActive = false);
    }
    _stepOutDelayTimer?.cancel();
    _stepOutDelayTimer = null;
    _lastStageAnchor = null;
    _lastStageKey = null;
    final projection = await _client.fetchDesktopProjection();
    if (mounted && projection.tiles.isNotEmpty) {
      setState(() => _desktopTiles = projection.tiles);
    }
    _activeMascot = projection.companionMascotId;
    _orbVisible = projection.companionOrbEnabled;
    _orbActuallyFloating = _orbVisible;
    unawaited(_windows.setMascot(_activeMascot));
    unawaited(_windows.setCompanionOrbVisible(_orbVisible));
  }

  void _handleCompanionOrbDocked() {
    _dockFallbackTimer?.cancel();
    _dockFallbackTimer = null;
    if (!_orbDockedLocally.value) {
      _orbDockedLocally.value = true;
    }
  }

  void _syncStageAnchor({
    required String stageKey,
    required String mascotId,
    required bool dockedExternally,
    required Offset haloCenterLogical,
    required double haloSize,
    required bool reducedMotion,
    String? statusLabel,
  }) {
    _lastStageAnchor = haloCenterLogical;
    _lastStageHaloSize = haloSize;
    _lastStageReducedMotion = reducedMotion;
    _activeMascot = mascotId;

    final isPageSwitch = _lastStageKey != stageKey;
    _lastStageKey = stageKey;

    if (dockedExternally == _orbActuallyFloating) {
      _stepOutDelayTimer?.cancel();
      _stepOutDelayTimer = null;
      if (_lastStageMascot != mascotId) {
        _lastStageMascot = mascotId;
        if (_orbActuallyFloating) {
          unawaited(_windows.setMascot(mascotId));
        }
      }
      return;
    }

    _lastStageMascot = mascotId;
    _stepOutDelayTimer?.cancel();
    _stepOutDelayTimer = null;
    _dockFallbackTimer?.cancel();
    _dockFallbackTimer = null;

    if (dockedExternally) {
      final delay = reducedMotion
          ? Duration.zero
          : (isPageSwitch ? const Duration(milliseconds: 320) : Duration.zero);

      void fireStepOut() {
        if (!mounted) return;
        _orbActuallyFloating = true;
        _orbVisible = true;
        _orbDockedLocally.value = false;
        final anchor = _lastStageAnchor ?? haloCenterLogical;
        unawaited(
          _windows.transitionCompanionOrb(
            dockedExternal: true,
            mascot: mascotId,
            anchorLogicalX: anchor.dx,
            anchorLogicalY: anchor.dy,
            anchorSize: _lastStageHaloSize ?? haloSize,
            reducedMotion: _lastStageReducedMotion,
            statusLabel: statusLabel,
          ),
        );
      }

      if (delay == Duration.zero) {
        fireStepOut();
      } else {
        // Hold live mascot visible inside the Step 5 halo during the 320 ms anticipation beat.
        _orbDockedLocally.value = true;
        _stepOutDelayTimer = Timer(delay, fireStepOut);
      }
    } else {
      // Only reached when transitioning from actually-floating -> docked (Step 5 -> Step 4 or toggle OFF).
      _orbActuallyFloating = false;
      _orbVisible = false;
      final delay = reducedMotion
          ? Duration.zero
          : (isPageSwitch ? const Duration(milliseconds: 220) : Duration.zero);

      if (reducedMotion) {
        _orbDockedLocally.value = true;
      } else {
        _orbDockedLocally.value = false;
        _dockFallbackTimer = Timer(
          Duration(milliseconds: delay.inMilliseconds + 720),
          _handleCompanionOrbDocked,
        );
      }

      void fireFlyBack() {
        if (!mounted) return;
        final anchor = _lastStageAnchor ?? haloCenterLogical;
        unawaited(
          _windows.transitionCompanionOrb(
            dockedExternal: false,
            mascot: mascotId,
            anchorLogicalX: anchor.dx,
            anchorLogicalY: anchor.dy,
            anchorSize: _lastStageHaloSize ?? haloSize,
            reducedMotion: _lastStageReducedMotion,
          ),
        );
      }

      if (delay == Duration.zero) {
        fireFlyBack();
      } else {
        _stepOutDelayTimer = Timer(delay, fireFlyBack);
      }
    }
  }

  void _unregisterStageAnchor() {
    _lastStageAnchor = null;
    _lastStageHaloSize = null;
  }

  void _handleWorkspaceEvent(Map<String, dynamic> ev) {
    if (!mounted) return;
    final eventType = ev['event']?.toString().trim() ?? '';
    if (eventType == 'companion-changed') {
      final cfg = ev['config'];
      if (cfg is Map) {
        final rawMascot = cfg['mascotId']?.toString().trim().toLowerCase();
        final nextMascot = (rawMascot != null && rawMascot.isNotEmpty)
            ? rawMascot
            : _activeMascot;
        final nextEnabled = cfg['enabled'] is bool
            ? cfg['enabled'] as bool
            : _orbVisible;
        _activeMascot = nextMascot;
        _orbVisible = nextEnabled;
        if (!_onboardingActive) {
          _orbActuallyFloating = nextEnabled;
          unawaited(_windows.setMascot(nextMascot));
          unawaited(_windows.setCompanionOrbVisible(nextEnabled));
        }
      }
      return;
    }
    final appId = ev['appId']?.toString().trim() ?? '';
    if (appId.isEmpty) return;
    if (appId == 'onboarding:complete') {
      unawaited(_completeOnboarding());
      return;
    }
    final docPath = ev['documentPath']?.toString().trim() ?? '';
    final popOut = ev['popOut'] is bool ? ev['popOut'] as bool : true;
    final target = docPath.isNotEmpty
        ? '$appId?doc=${Uri.encodeComponent(docPath)}'
        : appId;
    unawaited(_openApp(target, forcePopOut: popOut));
  }

  void _handleHostCommand(String cmd) {
    if (cmd == 'openSettings') {
      unawaited(_openSettings(null));
    } else if (cmd == 'toggleTheme') {
      _toggleTheme();
    } else if (cmd == 'toggleCompanionOrb') {
      _orbVisible = !_orbVisible;
      unawaited(_windows.setCompanionOrbVisible(_orbVisible));
    } else if (cmd.startsWith('switchMascot:')) {
      final raw = cmd.substring('switchMascot:'.length).trim().toLowerCase();
      if (raw == 'next') {
        final roster = FloatingCompanionScreen.allMascots;
        final idx = roster.indexOf(_activeMascot);
        _activeMascot = roster[(idx + 1) % roster.length];
        unawaited(_windows.setMascot(_activeMascot));
      } else if (raw.isNotEmpty) {
        _activeMascot = FloatingCompanionScreen.allMascots.contains(raw)
            ? raw
            : 'ino';
        unawaited(_windows.setMascot(_activeMascot));
      }
    } else if (cmd.startsWith('openApp:')) {
      final app = cmd.substring('openApp:'.length).trim();
      if (app.toLowerCase().startsWith('settings/')) {
        unawaited(_openSettings(app.substring('settings/'.length).trim()));
      } else if (app.isNotEmpty) {
        unawaited(_openApp(app));
      }
    } else if (cmd.startsWith('ask:')) {
      final prompt = cmd.substring('ask:'.length).trim();
      if (prompt.isNotEmpty) {
        unawaited(
          _screenRepo.dispatch(
            'ino',
            UiCommand(target: '.', signal: 'chat.screen.send', value: prompt),
          ),
        );
      }
    } else if (cmd == 'newChat') {
      unawaited(
        _screenRepo.dispatch(
          'ino',
          const UiCommand(target: '.', signal: 'chat.screen.new'),
        ),
      );
    }
  }

  void _toggleTheme() {
    final current =
        WidgetsBinding.instance.platformDispatcher.platformBrightness;
    _themeController.toggleBrightness(
      _themeController.mode == IcThemeMode.dark
          ? Brightness.dark
          : _themeController.mode == IcThemeMode.light
          ? Brightness.light
          : current,
    );
  }

  @override
  void dispose() {
    _stepOutDelayTimer?.cancel();
    _dockFallbackTimer?.cancel();
    _orbDockedLocally.dispose();
    unawaited(_workspaceEventsSub?.cancel());
    if (widget.kernelClient == null) unawaited(_client.dispose());
    if (widget.themeController == null) _themeController.dispose();
    super.dispose();
  }

  Future<void> _openSettings(String? pane) async {
    final spec = _windowCatalog.resolve(
      'settings',
      fallbackRole: WindowRole.inspector,
    );
    if (!kIsWeb) {
      final opened = await _windows.openSettingsWindow(pane: pane, spec: spec);
      if (opened) return;
    }
    if (mounted) {
      setState(() {
        _dockedSurface = DockedSurface(
          appId: 'settings',
          title: 'IntoChat Settings',
          spec: spec,
          initialPane: pane,
        );
      });
    }
  }

  Future<void> _openApp(String rawTarget, {bool? forcePopOut}) async {
    var appId = rawTarget.trim();
    String? docPath;
    final docSep = appId.indexOf('?doc=');
    if (docSep > 0) {
      docPath = Uri.decodeComponent(appId.substring(docSep + 5));
      appId = appId.substring(0, docSep).trim();
    }
    final norm = ScreenWindowCatalog.normalizeAppId(appId);
    if (norm == 'onboarding') {
      if (mounted) {
        setState(() => _onboardingActive = true);
      }
      return;
    }
    final isSecureVault = norm == 'vault-prompt';
    final isStudio = ArtCraftViewportScreen.isStudioApp(norm);
    final spec = _windowCatalog.resolve(
      norm,
      secure: isSecureVault,
      isStudio: isStudio,
    );
    final displayTitle = isSecureVault
        ? 'IntoChat PIN-Vault'
        : 'IntoChat · ${norm[0].toUpperCase()}${norm.substring(1)}';

    if (spec.role == WindowRole.sheet) {
      if (_windowApp != null && !kIsWeb) {
        await _windows.openSecureWindow(
          appId: norm,
          title: displayTitle,
          uri: docPath ?? '',
          spec: spec,
        );
        return;
      }
      if (!kIsWeb && isSecureVault) {
        unawaited(_windows.setWindowSecure(true));
      }
      if (mounted) {
        setState(() {
          _sheetSurface = DockedSurface(
            appId: norm,
            title: displayTitle,
            spec: spec,
            uri: docPath ?? '',
          );
        });
      }
      return;
    }

    final shouldPopOut = forcePopOut ?? true;
    if (!kIsWeb && shouldPopOut) {
      final opened = await _windows.openWindow(
        appId: norm,
        title: displayTitle,
        uri: docPath ?? '',
        secure: isSecureVault,
        spec: spec,
      );
      if (opened) return;
    }

    if (mounted) {
      setState(() {
        _dockedSurface = DockedSurface(
          appId: norm,
          title: displayTitle,
          spec: spec,
          uri: docPath ?? '',
        );
      });
    }
  }

  void _closeSheet() {
    if (_sheetSurface?.appId == 'vault-prompt' && !kIsWeb) {
      unawaited(_windows.setWindowSecure(false));
    }
    if (mounted) setState(() => _sheetSurface = null);
  }

  Future<void> _popOutDocked(DockedSurface surface) async {
    final opened = await _windows.openWindow(
      appId: surface.appId,
      title: surface.title,
      uri: surface.uri,
      spec: surface.spec,
    );
    if (opened && mounted) {
      setState(() => _dockedSurface = null);
    }
  }

  void _handleScreenIntent(UiIntent intent) {
    final k = intent.kind.toLowerCase();
    final arg = intent.arg?.trim() ?? '';
    if (k == 'closewindow') {
      if (_sheetSurface != null) return _closeSheet();
      if (mounted && _onboardingActive) {
        setState(() => _onboardingActive = false);
      }
      if (mounted && _consoleOpen) setState(() => _consoleOpen = false);
      return;
    }
    if (k == 'opensettings') {
      if (mounted && _consoleOpen) setState(() => _consoleOpen = false);
      unawaited(_openSettings(arg.isEmpty ? null : arg));
      return;
    }
    if (k == 'openwindow' || k == 'navigate') {
      if (arg.isEmpty) return;
      if (mounted && _consoleOpen) setState(() => _consoleOpen = false);
      if (arg == 'onboarding:complete') {
        unawaited(_completeOnboarding());
      } else if (arg == 'console:close') {
        if (mounted && _consoleOpen) setState(() => _consoleOpen = false);
        if (_isConsole) unawaited(_windows.hideConsoleWindow());
      } else if (arg == 'console') {
        if (mounted) setState(() => _consoleOpen = true);
      } else if (arg == 'toggle-theme') {
        _toggleTheme();
      } else if (arg == 'toggle-companion') {
        _orbVisible = !_orbVisible;
        unawaited(_windows.setCompanionOrbVisible(_orbVisible));
      } else if (arg == 'new-chat') {
        _handleHostCommand('newChat');
      } else if (arg.startsWith('ask:')) {
        _handleHostCommand(arg);
      } else if (_windowApp != null && !kIsWeb) {
        unawaited(_windows.sendHostCommand('openApp:$arg'));
      } else {
        unawaited(_openApp(arg));
      }
    }
  }

  Widget _buildAppSurface(
    String appId, {
    String? documentPath,
    String? initialPane,
    VoidCallback? onClose,
  }) {
    if (ArtCraftViewportScreen.isStudioApp(appId)) {
      return ArtCraftViewportScreen(
        studioId: appId,
        documentPath: documentPath ?? IntoChatOSHostEnv.cliWindowUri,
        kernelClient: _client,
        screenRepository: _screenRepo,
        windowService: _windows,
        onClose: onClose,
      );
    }
    return NeuronWindowScreen(
      appId: appId,
      title: IntoChatOSHostEnv.cliWindowTitle,
      initialPane: appId == 'settings' ? initialPane : null,
      repository: _screenRepo,
      onClose: onClose,
      onIntent: _handleScreenIntent,
      onCommandDispatched: (app, cmd) =>
          unawaited(_callMedia.handleScreenCommand(app, cmd)),
    );
  }

  @override
  Widget build(BuildContext context) {
    Widget home;
    if (_isOrb) {
      home = FloatingCompanionScreen(windowService: _windows);
    } else if (_isConsole) {
      home = NeuronWindowScreen(
        appId: 'console',
        repository: _screenRepo,
        onClose: () => unawaited(_windows.hideConsoleWindow()),
        onIntent: (intent) {
          _handleScreenIntent(intent);
          unawaited(_windows.hideConsoleWindow());
        },
      );
    } else if (_isTray) {
      home = TrayFlyoutScreen(
        apps: _desktopTiles,
        onLaunchApp: (cmd) {
          if (cmd.startsWith('/open ')) {
            _handleHostCommand('openApp:${cmd.substring(6).trim()}');
          }
          unawaited(_windows.hideConsoleWindow());
        },
        onOpenSettings: () {
          unawaited(_openSettings(null));
          unawaited(_windows.hideConsoleWindow());
        },
        onQuit: () => unawaited(_windows.sendHostCommand('quit')),
        onDismiss: () => unawaited(_windows.hideConsoleWindow()),
      );
    } else if (_windowApp != null && _windowApp!.isNotEmpty) {
      home = _buildAppSurface(_windowApp!);
    } else {
      final primary = NeuronWindowScreen(
        appId: _onboardingActive ? 'onboarding' : 'ino',
        repository: _screenRepo,
        onIntent: _handleScreenIntent,
        onCommandDispatched: _onboardingActive
            ? (_, cmd) {
                if (cmd.signal == 'onboarding.finish' ||
                    cmd.signal == 'onboarding.skip') {
                  unawaited(
                    Future<void>.delayed(
                      const Duration(milliseconds: 250),
                      _completeOnboarding,
                    ),
                  );
                }
              }
            : (app, cmd) => unawaited(_callMedia.handleScreenCommand(app, cmd)),
      );
      home = SurfaceHost(
        primary: primary,
        docked: _onboardingActive ? null : _dockedSurface,
        sheet: _sheetSurface,
        consoleOpen: _onboardingActive ? false : _consoleOpen,
        buildSurface: (surface, {onClose}) => _buildAppSurface(
          surface.appId,
          documentPath: surface.uri.isEmpty ? null : surface.uri,
          initialPane: surface.initialPane,
          onClose: onClose,
        ),
        consoleBuilder: (_) => NeuronWindowScreen(
          appId: 'console',
          repository: _screenRepo,
          onClose: () => setState(() => _consoleOpen = false),
          onIntent: _handleScreenIntent,
        ),
        onCloseDocked: () => setState(() => _dockedSurface = null),
        onPopOutDocked: (surface) => unawaited(_popOutDocked(surface)),
        onCloseSheet: _closeSheet,
        onCloseConsole: () => setState(() => _consoleOpen = false),
      );
    }

    return IcRootApp(
      title: IntoChatOSHostEnv.cliWindowTitle ?? 'IntoChat',
      themeController: _themeController,
      transparentCanvas: _isOrb || _isConsole || _isTray,
      home: CompanionStageBridge(
        onSyncStageAnchor: _syncStageAnchor,
        onUnregisterStageAnchor: _unregisterStageAnchor,
        orbDockedLocally: _orbDockedLocally,
        child: home,
      ),
    );
  }
}
