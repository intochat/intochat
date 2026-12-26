import 'dart:async';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/widgets.dart';

import '../core/design/ic_theme.dart';
import '../core/neuron_ui/screen_view_model.dart';
import '../core/transport/host_env.dart';
import '../core/transport/kernel_client.dart';
import '../core/window/desktop_window_service.dart';
import '../features/chat/chat_repository.dart';
import '../features/chat/chat_view_model.dart';
import '../features/chat/chat_workspace_screen.dart';
import '../features/companion/floating_companion_screen.dart';
import '../features/console/standalone_console_screen.dart';
import '../features/windows/neuron_window_screen.dart';

final class IntoChatApp extends StatefulWidget {
  const IntoChatApp({
    super.key,
    this.kernelClient,
    this.windowService,
    this.themeController,
    this.isCompanionOrbOverride,
    this.isConsoleOverride,
    this.windowAppOverride,
  });

  final KernelClient? kernelClient;
  final DesktopWindowService? windowService;
  final IcThemeController? themeController;
  final bool? isCompanionOrbOverride;
  final bool? isConsoleOverride;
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
  String? _webActiveApp;

  bool get _isOrb =>
      widget.isCompanionOrbOverride ?? IntoChatOSHostEnv.isCompanionOrbWindow;
  bool get _isConsole =>
      widget.isConsoleOverride ?? IntoChatOSHostEnv.isStandaloneConsoleWindow;
  String? get _windowApp =>
      widget.windowAppOverride ?? IntoChatOSHostEnv.windowApp;

  @override
  void initState() {
    super.initState();
    _client = widget.kernelClient ??
        KernelClient(
          baseUri: IntoChatOSHostEnv.resolveBaseUri(),
          presenceToken: IntoChatOSHostEnv.resolvePresenceToken(),
        );
    _windows = widget.windowService ?? DesktopWindowService();
    _themeController = widget.themeController ?? IcThemeController();
    _screenRepo = KernelScreenRepository(_client);
    _chatVm = ChatViewModel(BrainChatRepository(_client));

    _windows.listenHostCommands((cmd) {
      if (cmd == 'openSettings') {
        unawaited(_openSettings(null));
      }
    });
    if (!_isOrb && !_isConsole) {
      unawaited(_client.authenticateLocalPresence());
    }
  }

  @override
  void dispose() {
    _chatVm.dispose();
    if (widget.kernelClient == null) unawaited(_client.dispose());
    if (widget.themeController == null) _themeController.dispose();
    super.dispose();
  }

  Future<void> _openSettings(String? pane) async {
    if (!kIsWeb) {
      final opened = await _windows.openSettingsWindow(pane: pane);
      if (opened) return;
    }
    if (mounted) setState(() => _webActiveApp = 'settings');
  }

  Future<void> _openApp(String appId) async {
    if (!kIsWeb) {
      final title =
          'IntoChat · ${appId[0].toUpperCase()}${appId.substring(1)}';
      final opened = await _windows.openWindow(appId: appId, title: title);
      if (opened) return;
    }
    if (mounted) setState(() => _webActiveApp = appId);
  }

  @override
  Widget build(BuildContext context) {
    Widget home;
    if (_isOrb) {
      home = FloatingCompanionScreen(windowService: _windows);
    } else if (_isConsole) {
      home = StandaloneConsoleScreen(
        onSubmit: (text) {
          if (text.startsWith('/open ')) {
            final app = text.substring(6).trim().split('/').first;
            unawaited(_openApp(app));
          } else {
            unawaited(_chatVm.sendMessage.execute(text));
            unawaited(_windows.focusMainWindow());
          }
          unawaited(_windows.hideConsoleWindow());
        },
        onDismiss: () => unawaited(_windows.hideConsoleWindow()),
      );
    } else if (_windowApp != null && _windowApp!.isNotEmpty) {
      home = NeuronWindowScreen(
        appId: _windowApp!,
        title: IntoChatOSHostEnv.cliWindowTitle,
        repository: _screenRepo,
      );
    } else if (_webActiveApp != null) {
      home = NeuronWindowScreen(
        appId: _webActiveApp!,
        repository: _screenRepo,
        onClose: () => setState(() => _webActiveApp = null),
      );
    } else {
      home = ChatWorkspaceScreen(
        viewModel: _chatVm,
        userName: _client.displayName ?? 'Owner',
        onOpenSettings: (pane) => unawaited(_openSettings(pane)),
        onOpenApp: (app) => unawaited(_openApp(app)),
        onToggleTheme: () {
          final current =
              WidgetsBinding.instance.platformDispatcher.platformBrightness;
          _themeController.toggleBrightness(
            _themeController.mode == IcThemeMode.dark
                ? Brightness.dark
                : _themeController.mode == IcThemeMode.light
                ? Brightness.light
                : current,
          );
        },
      );
    }

    return IcRootApp(
      title: IntoChatOSHostEnv.cliWindowTitle ?? 'IntoChat',
      themeController: _themeController,
      home: home,
    );
  }
}
