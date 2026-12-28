import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';

import 'dart:async';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/host_env.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';
import 'package:intochat_os_flutter_shell/runtime/window/window_spec.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_repository.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_view_model.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_workspace_screen.dart';
import 'package:intochat_os_flutter_shell/features/activity/activity_and_notifications_controller.dart';
import 'package:intochat_os_flutter_shell/shell/floating_companion_screen.dart';
import 'package:intochat_os_flutter_shell/shell/standalone_console_screen.dart';
import 'package:intochat_os_flutter_shell/shell/surface_host.dart';
import 'package:intochat_os_flutter_shell/shell/tray_flyout_screen.dart';
import 'package:intochat_os_flutter_shell/features/studios/artcraft_viewport_screen.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';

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
  late final ChatViewModel _chatVm;
  late final ActivityAndNotificationsController _activity;
  final ScreenWindowCatalog _windowCatalog = ScreenWindowCatalog();
  DockedSurface? _dockedSurface;
  DockedSurface? _sheetSurface;
  bool _consoleOpen = false;
  bool _orbVisible = false;
  String _activeMascot = 'ino';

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
    _chatVm = ChatViewModel(BrainChatRepository(_client));
    _activity = ActivityAndNotificationsController(_client);
    _chatVm.addListener(_syncCompanionMood);

    _windows.listenHostCommands(_handleHostCommand);
    if (!_isOrb) {
      unawaited(_bootstrapSession());
      _activity.start();
    }
  }

  Future<void> _bootstrapSession() async {
    await _client.authenticateLocalPresence();
    final specs = await _client.fetchWindowSpecs();
    if (specs.isNotEmpty) {
      _windowCatalog.updateAll(specs);
    }
  }

  void _syncCompanionMood() {
    if (_isOrb || _isConsole || kIsWeb) return;
    final mood = _chatVm.errorMessage != null
        ? 'error'
        : _chatVm.isStreaming
        ? (_chatVm.streamText.isNotEmpty ? 'speaking' : 'thinking')
        : 'idle';
    unawaited(_windows.pushCompanionState(persona: _activeMascot, state: mood));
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
        unawaited(_chatVm.sendMessage.execute(prompt));
      }
    } else if (cmd == 'newChat') {
      unawaited(_chatVm.createNewChat.execute());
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
    _chatVm.removeListener(_syncCompanionMood);
    _chatVm.dispose();
    _activity.dispose();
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
    final wasSecure = _sheetSurface?.appId == 'vault-prompt';
    if (wasSecure && !kIsWeb) {
      unawaited(_windows.setWindowSecure(false));
    }
    if (mounted) {
      setState(() => _sheetSurface = null);
    }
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

  void _handleConsoleSubmit(String text) {
    if (text == '/new') {
      if (_isConsole && !kIsWeb) {
        unawaited(_windows.sendHostCommand('newChat'));
        unawaited(_windows.focusMainWindow());
      } else {
        unawaited(_chatVm.createNewChat.execute());
      }
    } else if (text == '/toggle theme') {
      if (_isConsole && !kIsWeb) {
        unawaited(_windows.sendHostCommand('toggleTheme'));
      } else {
        _toggleTheme();
      }
    } else if (text == '/toggle companion') {
      if (_isConsole && !kIsWeb) {
        unawaited(_windows.sendHostCommand('toggleCompanionOrb'));
      } else {
        _orbVisible = !_orbVisible;
        unawaited(_windows.setCompanionOrbVisible(_orbVisible));
      }
    } else if (text.startsWith('/open ')) {
      final raw = text.substring(6).trim();
      if (raw.toLowerCase().startsWith('settings/')) {
        final pane = raw.substring('settings/'.length).trim();
        if (_isConsole && !kIsWeb) {
          unawaited(_windows.sendHostCommand('openApp:settings/$pane'));
        } else {
          unawaited(_openSettings(pane));
        }
      } else {
        final app = raw.split('/').first;
        if (_isConsole && !kIsWeb) {
          unawaited(_windows.sendHostCommand('openApp:$app'));
        } else {
          unawaited(_openApp(app));
        }
      }
    } else {
      if (_isConsole && !kIsWeb) {
        unawaited(_windows.sendHostCommand('ask:$text'));
        unawaited(_windows.focusMainWindow());
      } else {
        unawaited(_chatVm.sendMessage.execute(text));
      }
    }
    if (_isConsole) {
      unawaited(_windows.hideConsoleWindow());
    } else if (mounted) {
      setState(() => _consoleOpen = false);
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
      onIntent: (intent) {
        final k = intent.kind.toLowerCase();
        if ((k == 'openwindow' || k == 'navigate') &&
            intent.arg != null &&
            intent.arg!.isNotEmpty) {
          if (_windowApp != null && !kIsWeb) {
            unawaited(_windows.sendHostCommand('openApp:${intent.arg!}'));
          } else {
            unawaited(_openApp(intent.arg!));
          }
        } else if (k == 'opensettings') {
          unawaited(_openSettings(intent.arg));
        }
      },
    );
  }

  @override
  Widget build(BuildContext context) {
    Widget home;
    if (_isOrb) {
      home = FloatingCompanionScreen(windowService: _windows);
    } else if (_isConsole) {
      home = StandaloneConsoleScreen(
        onSubmit: _handleConsoleSubmit,
        onDismiss: () => unawaited(_windows.hideConsoleWindow()),
      );
    } else if (_isTray) {
      home = TrayFlyoutScreen(
        onLaunchApp: (cmd) {
          _handleConsoleSubmit(cmd);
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
      home = SurfaceHost(
        primary: ListenableBuilder(
          listenable: _activity,
          builder: (_, _) => ChatWorkspaceScreen(
            viewModel: _chatVm,
            activityController: _activity,
            userName: _client.displayName ?? 'Owner',
            assistantName: _activity.assistantName,
            onOpenSettings: (pane) => unawaited(_openSettings(pane)),
            onOpenApp: (app) => unawaited(_openApp(app)),
            onToggleTheme: _toggleTheme,
            onToggleCompanion: () {
              _orbVisible = !_orbVisible;
              unawaited(_windows.setCompanionOrbVisible(_orbVisible));
            },
            onOpenConsole: () => setState(() => _consoleOpen = true),
          ),
        ),
        docked: _dockedSurface,
        sheet: _sheetSurface,
        consoleOpen: _consoleOpen,
        buildSurface: (surface, {onClose}) => _buildAppSurface(
          surface.appId,
          documentPath: surface.uri.isEmpty ? null : surface.uri,
          initialPane: surface.initialPane,
          onClose: onClose,
        ),
        consoleBuilder: (_) => StandaloneConsoleScreen(
          onSubmit: _handleConsoleSubmit,
          onDismiss: () => setState(() => _consoleOpen = false),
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
      home: home,
    );
  }
}
