import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../../src/widgets/ino/ino_orb_v2.dart';
import '../windowing/host_window_manager.dart';

/// Dart bridge over `MethodChannel('intochat.os/host_shell')` that syncs
/// [InoPersonaState] to the native Menu Bar / System Tray, handles inbound tray
/// actions, and manages the opt-in floating circular Ino Companion Orb.
class HostTrayAndOrbController extends ChangeNotifier {
  HostTrayAndOrbController({
    this.channel = kHostShellChannel,
    this.onStartVoiceRecord,
    this.onOpenChat,
    this.onOpenConsole,
    this.onOpenSettings,
    this.onCompanionOrbToggled,
  }) {
    channel.setMethodCallHandler(_handleNativeCall);
  }

  final MethodChannel channel;
  final VoidCallback? onStartVoiceRecord;
  final VoidCallback? onOpenChat;
  final VoidCallback? onOpenConsole;
  final VoidCallback? onOpenSettings;
  final ValueChanged<bool>? onCompanionOrbToggled;

  InoPersonaState _personaState = InoPersonaState.idle;
  bool _companionOrbEnabled = false;

  InoPersonaState get personaState => _personaState;

  /// Opt-in floating circular Ino Companion Orb — **off by default**.
  bool get companionOrbEnabled => _companionOrbEnabled;

  /// Pushes the active [InoPersonaState] to the native Menu Bar / System Tray.
  Future<void> syncPersonaState(InoPersonaState state) async {
    if (_personaState == state) return;
    _personaState = state;
    notifyListeners();
    try {
      await channel.invokeMethod<void>('updatePresenceState', {
        'state': state.name,
      });
    } on MissingPluginException {
      // Ignore when native tray runner is not attached (e.g. widget tests).
    } on PlatformException {
      // Ignore platform errors to keep UI responsive.
    }
  }

  /// Toggles the opt-in floating circular Ino Companion Orb window.
  Future<void> setCompanionOrbEnabled(bool enabled) async {
    if (_companionOrbEnabled == enabled) return;
    _companionOrbEnabled = enabled;
    notifyListeners();
    onCompanionOrbToggled?.call(enabled);
    try {
      await channel.invokeMethod<void>('setCompanionOrbVisible', {
        'visible': enabled,
        'enabled': enabled,
      });
    } on MissingPluginException {
      // Ignore when native runner is not attached.
    } on PlatformException {
      // Ignore platform errors.
    }
  }

  Future<dynamic> _handleNativeCall(MethodCall call) async {
    final method = call.method == 'onHostCommand' && call.arguments is Map
        ? ((call.arguments as Map)['command'] as String? ?? '')
        : call.method;
    switch (method) {
      case 'startVoiceRecord':
        onStartVoiceRecord?.call();
      case 'openChat':
        onOpenChat?.call();
      case 'openConsole':
        onOpenConsole?.call();
      case 'openSettings':
        onOpenSettings?.call();
      case 'toggleCompanionOrb':
        final args = call.arguments;
        final next = args is Map && args['enabled'] is bool
            ? args['enabled'] as bool
            : !_companionOrbEnabled;
        _companionOrbEnabled = next;
        notifyListeners();
        onCompanionOrbToggled?.call(next);
    }
  }

  @override
  void dispose() {
    channel.setMethodCallHandler(null);
    super.dispose();
  }
}

/// Chromeless, transparent, circular `88×88` companion root widget for
/// `--into-window-kind=orb`.
///
/// Renders [InoOrbV2] with 1-click voice/open-chat trigger and respects
/// `UiMotion.effectiveDuration` reduced-motion contracts.
class InoCompanionOrbApp extends StatelessWidget {
  const InoCompanionOrbApp({
    super.key,
    this.state = InoPersonaState.idle,
    this.onTap,
    this.onSecondaryTap,
  });

  final InoPersonaState state;
  final VoidCallback? onTap;
  final VoidCallback? onSecondaryTap;

  @override
  Widget build(BuildContext context) {
    final pressDuration = UiMotion.effectiveDuration(
      context,
      const Duration(milliseconds: 120),
    );
    return MaterialApp(
      debugShowCheckedModeBanner: false,
      theme: ThemeData(
        canvasColor: Colors.transparent,
        scaffoldBackgroundColor: Colors.transparent,
      ),
      home: Scaffold(
        backgroundColor: Colors.transparent,
        body: Center(
          child: Semantics(
            button: true,
            label: 'Ino Companion Orb',
            child: GestureDetector(
              key: const ValueKey('ino-companion-orb-button'),
              onTap: onTap ?? _defaultOpenChat,
              onSecondaryTap: onSecondaryTap ?? _defaultStartVoice,
              child: AnimatedContainer(
                duration: pressDuration,
                width: 88,
                height: 88,
                alignment: Alignment.center,
                decoration: const BoxDecoration(shape: BoxShape.circle),
                child: InoOrbV2(personaState: state, size: 72),
              ),
            ),
          ),
        ),
      ),
    );
  }

  static void _defaultOpenChat() {
    kHostShellChannel.invokeMethod<void>('openChat').ignore();
  }

  static void _defaultStartVoice() {
    kHostShellChannel.invokeMethod<void>('startVoiceRecord').ignore();
  }
}
