import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../desktop/launcher/command_palette.dart';
import '../windowing/host_window_manager.dart';

/// Root Flutter application for the standalone frameless `680×440` floating
/// spotlight Console window (`--into-window-kind=console`).
class StandaloneConsoleApp extends StatelessWidget {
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
      color: Color(0xFF1F5EFF),
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'codebase',
      name: 'Codebase',
      category: 'Pinned',
      icon: LucideIcons.code2,
      color: Color(0xFF2563EB),
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'files',
      name: 'Files',
      category: 'Pinned',
      icon: LucideIcons.folder,
      color: Color(0xFF0EA5E9),
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'marketplace',
      name: 'Knowledge Packs',
      category: 'Pinned',
      icon: LucideIcons.package,
      color: Color(0xFF8B5CF6),
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'figcraft',
      name: 'FigCraft & Creative Studios',
      category: 'Studios',
      icon: LucideIcons.palette,
      color: Color(0xFFEC4899),
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'settings',
      name: 'Settings',
      category: 'System',
      icon: LucideIcons.settings,
      color: Color(0xFF64748B),
      neuronUri: '',
    ),
  ];

  void _invokeSafe(String method, [Map<String, Object?>? args]) {
    channel.invokeMethod<void>(method, args).catchError((_) {});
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

  @override
  Widget build(BuildContext context) {
    final baseTheme = UiTheme.light('warm-paper');
    return MaterialApp(
      debugShowCheckedModeBanner: false,
      theme: baseTheme.copyWith(
        canvasColor: Colors.transparent,
        scaffoldBackgroundColor: Colors.transparent,
      ),
      home: Scaffold(
        backgroundColor: Colors.transparent,
        body: CommandPalette(
          standalone: true,
          apps: apps,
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
        ),
      ),
    );
  }
}
