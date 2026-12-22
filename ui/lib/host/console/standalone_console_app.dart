import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../desktop/launcher/command_palette.dart';
import '../windowing/host_window_manager.dart';

class StandaloneConsoleApp extends StatefulWidget {
  const StandaloneConsoleApp({
    super.key,
    this.channel = kHostShellChannel,
    this.apps = _defaultApps,
  });

  final MethodChannel channel;
  final List<SmartAppTileSpec> apps;

  static const List<SmartAppTileSpec> _defaultApps = [
    SmartAppTileSpec(
      id: 'notes',
      name: 'Notes & Recorder',
      category: 'Pinned',
      icon: LucideIcons.fileText,
      color: Colors.blueAccent,
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'codebase',
      name: 'Codebase',
      category: 'Pinned',
      icon: LucideIcons.code2,
      color: Colors.blue,
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'files',
      name: 'Files',
      category: 'Pinned',
      icon: LucideIcons.folder,
      color: Colors.lightBlue,
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'marketplace',
      name: 'Marketplace',
      category: 'Pinned',
      icon: LucideIcons.package,
      color: Colors.deepPurple,
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'figcraft',
      name: 'FigCraft',
      category: 'Studios',
      icon: LucideIcons.palette,
      color: Colors.pink,
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'gridcraft',
      name: 'GridCraft',
      category: 'Studios',
      icon: LucideIcons.table,
      color: Colors.teal,
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'photocraft',
      name: 'PhotoCraft',
      category: 'Studios',
      icon: LucideIcons.image,
      color: Colors.cyan,
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'filmcraft',
      name: 'FilmCraft',
      category: 'Studios',
      icon: LucideIcons.film,
      color: Colors.purple,
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'settings',
      name: 'Settings',
      category: 'System',
      icon: LucideIcons.settings,
      color: Colors.blueGrey,
      neuronUri: '',
    ),
  ];

  @override
  State<StandaloneConsoleApp> createState() => _StandaloneConsoleAppState();
}

class _StandaloneConsoleAppState extends State<StandaloneConsoleApp> {
  int _focusNonce = 0;

  @override
  void initState() {
    super.initState();
    widget.channel.setMethodCallHandler(_handleNativeCall);
  }

  @override
  void didUpdateWidget(covariant StandaloneConsoleApp oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.channel != widget.channel) {
      oldWidget.channel.setMethodCallHandler(null);
      widget.channel.setMethodCallHandler(_handleNativeCall);
    }
  }

  @override
  void dispose() {
    widget.channel.setMethodCallHandler(null);
    super.dispose();
  }

  Future<dynamic> _handleNativeCall(MethodCall call) async {
    final args = call.arguments;
    final method = call.method == 'onHostCommand' && args is Map
        ? (args['command'] as String? ?? '')
        : call.method;
    if (method == 'onConsoleShown' && mounted) {
      setState(() => _focusNonce++);
    }
  }

  void _invokeSafe(String method, [Map<String, Object?>? args]) {
    widget.channel.invokeMethod<void>(method, args).catchError((_) {});
  }

  void _hideConsole() => _invokeSafe('hideConsoleWindow');

  void _launchApp(String appId) {
    _hideConsole();
    final norm = HostWindowManager.normalizeAppId(appId);
    if (HostWindowManager.isPrimaryChatApp(norm)) {
      _invokeSafe('focusMainWindow');
      return;
    }
    _invokeSafe('openNativeWindow', {
      'appId': norm,
      'title': HostWindowManager.plainHumanTitleFor(norm),
    });
  }

  void _askIno(String prompt) {
    _hideConsole();
    _invokeSafe('focusMainWindow', {'prompt': prompt});
  }

  ThemeData _transparentTheme(ThemeData base) => base.copyWith(
    canvasColor: Colors.transparent,
    scaffoldBackgroundColor: Colors.transparent,
  );

  Widget _buildCommandPalette() => CommandPalette(
    standalone: true,
    focusNonce: _focusNonce,
    apps: widget.apps,
    onClose: _hideConsole,
    onLaunchApp: _launchApp,
    onAskIno: _askIno,
    onStartVoiceRecord: () {
      _hideConsole();
      _invokeSafe('startVoiceRecord');
    },
    onSwitchMascot: (mascot) {
      _hideConsole();
      _invokeSafe('setMascot', {'mascot': mascot});
    },
    onToggleCompanion: () {
      _hideConsole();
      _invokeSafe('toggleCompanionOrb');
    },
    onCheckForUpdates: () {
      _hideConsole();
      _invokeSafe('checkForUpdates');
    },
  );

  @override
  Widget build(BuildContext context) => MaterialApp(
    debugShowCheckedModeBanner: false,
    themeMode: ThemeMode.system,
    theme: _transparentTheme(UiTheme.light('warm-paper')),
    darkTheme: _transparentTheme(UiTheme.dark('warm-paper')),
    home: Scaffold(
      backgroundColor: Colors.transparent,
      body: _buildCommandPalette(),
    ),
  );
}
