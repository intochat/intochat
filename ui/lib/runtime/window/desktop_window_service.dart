import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';

import 'package:intochat_os_flutter_shell/runtime/window/window_spec.dart';

const MethodChannel kHostShellChannel = MethodChannel('intochat.os/host_shell');

typedef CompanionStateHandler = void Function(
  String persona,
  String state,
  String activeToolLabel,
);

final class DesktopWindowService {
  DesktopWindowService([this._channel = kHostShellChannel]);

  final MethodChannel _channel;
  void Function(String command)? _onHostCommand;
  CompanionStateHandler? _onCompanionState;
  VoidCallback? _onCompanionDocked;
  bool _handlerBound = false;

  void _ensureHandlerBound() {
    if (_handlerBound || kIsWeb) return;
    _handlerBound = true;
    _channel.setMethodCallHandler((call) async {
      final args = call.arguments;
      if (call.method == 'onHostCommand' &&
          args is Map &&
          args['command'] is String) {
        final cmd = args['command'] as String;
        if (cmd == 'companionOrbDocked') {
          _onCompanionDocked?.call();
        }
        _onHostCommand?.call(cmd);
      } else if (call.method == 'onCompanionDocked') {
        _onCompanionDocked?.call();
      } else if (call.method == 'onCompanionState' && args is Map) {
        _onCompanionState?.call(
          args['persona']?.toString() ?? 'ino',
          args['state']?.toString() ?? 'idle',
          args['activeToolLabel']?.toString() ?? '',
        );
      }
      return null;
    });
  }

  void listenHostCommands(void Function(String command) handler) {
    _onHostCommand = handler;
    _ensureHandlerBound();
  }

  void listenCompanionState(CompanionStateHandler handler) {
    _onCompanionState = handler;
    _ensureHandlerBound();
  }

  void listenCompanionDocked(VoidCallback handler) {
    _onCompanionDocked = handler;
    _ensureHandlerBound();
  }

  Future<bool> sendHostCommand(String command) async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('sendHostCommand', {
            'command': command,
          }) ??
          false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  Future<bool> pushCompanionState({
    required String persona,
    required String state,
    String activeToolLabel = '',
  }) async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('pushCompanionState', {
            'persona': persona,
            'state': state,
            'activeToolLabel': activeToolLabel,
          }) ??
          false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  Future<bool> prewarmCompanionOrb({required String mascot}) async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('prewarmCompanionOrb', {
            'mascot': mascot,
          }) ??
          false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  Future<bool> transitionCompanionOrb({
    required bool dockedExternal,
    required String mascot,
    double? anchorLogicalX,
    double? anchorLogicalY,
    double? anchorSize,
    bool reducedMotion = false,
    String? statusLabel,
  }) async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('transitionCompanionOrb', {
            'dockedExternal': dockedExternal,
            'mascot': mascot,
            'anchorLogicalX': ?anchorLogicalX,
            'anchorLogicalY': ?anchorLogicalY,
            'anchorSize': ?anchorSize,
            'reducedMotion': reducedMotion,
            if (statusLabel != null && statusLabel.isNotEmpty)
              'statusLabel': statusLabel,
          }) ??
          false;
    } on MissingPluginException {
      return setCompanionOrbVisible(dockedExternal);
    } on PlatformException {
      return setCompanionOrbVisible(dockedExternal);
    }
  }

  Future<bool> setCompanionOrbVisible(bool visible) async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('setCompanionOrbVisible', {
            'visible': visible,
          }) ??
          false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  Future<bool> setMascot(String mascot) async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('setMascot', {
            'mascot': mascot,
          }) ??
          false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  Future<bool> openWindow({
    required String appId,
    required String title,
    String uri = '',
    bool secure = false,
    WindowSpec? spec,
  }) async {
    if (kIsWeb) return false;
    try {
      final payload = <String, Object>{
        'appId': appId,
        'title': title,
        'uri': uri,
        'secure': secure,
        ...?spec?.toHostArgs(),
      };
      return await _channel.invokeMethod<bool>('openNativeWindow', payload) ??
          false;
    } on MissingPluginException catch (e) {
      debugPrint('openNativeWindow MissingPluginException for $appId: $e');
      return false;
    } on PlatformException catch (e) {
      debugPrint('openNativeWindow PlatformException for $appId: $e');
      return false;
    }
  }

  Future<bool> openSecureWindow({
    required String appId,
    required String title,
    String uri = '',
    WindowSpec? spec,
  }) => openWindow(
    appId: appId,
    title: title,
    uri: uri,
    secure: true,
    spec: spec ?? WindowSpec.defaultsForRole(WindowRole.sheet),
  );

  Future<bool> setWindowTitle(String title) async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('setWindowTitle', {
            'title': title,
          }) ??
          false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  Future<bool> setWindowDirty(bool dirty) async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('setWindowDirty', {
            'dirty': dirty,
          }) ??
          false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  Future<bool> setWindowSecure(bool enabled) async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('setWindowSecure', {
            'enabled': enabled,
          }) ??
          false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  Future<bool> openSettingsWindow({String? pane, WindowSpec? spec}) =>
      openWindow(
        appId: 'settings',
        title: 'IntoChat Settings',
        uri: pane != null && pane.isNotEmpty ? 'settings/$pane' : '',
        spec: spec ?? WindowSpec.defaultsForRole(WindowRole.inspector),
      );

  Future<bool> focusMainWindow() async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('focusMainWindow') ?? false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  Future<void> hideConsoleWindow() async {
    if (kIsWeb) return;
    try {
      await _channel.invokeMethod<void>('hideConsoleWindow');
    } on MissingPluginException {
      return;
    } on PlatformException {
      return;
    }
  }

  Future<void> startOrbDrag() async {
    if (kIsWeb) return;
    try {
      await _channel.invokeMethod<void>('startOrbDrag');
    } on MissingPluginException {
      return;
    } on PlatformException {
      return;
    }
  }

  Future<void> closeWindow(String appId) async {
    if (kIsWeb) return;
    try {
      await _channel.invokeMethod<void>('closeNativeWindow', {'appId': appId});
    } on MissingPluginException {
      return;
    } on PlatformException {
      return;
    }
  }

  Future<List<String>> pickFiles({
    String? filterName,
    String? filterSpec,
    bool allowMultiple = true,
  }) async {
    if (kIsWeb) return const [];
    try {
      final raw = await _channel.invokeMethod<List<Object?>>('pickFiles', {
        if (filterName != null && filterName.isNotEmpty)
          'filterName': filterName,
        if (filterSpec != null && filterSpec.isNotEmpty)
          'filterSpec': filterSpec,
        'allowMultiple': allowMultiple,
      });
      if (raw == null) return const [];
      return [
        for (final item in raw)
          if (item is String && item.trim().isNotEmpty) item.trim(),
      ];
    } on MissingPluginException {
      return const [];
    } on PlatformException {
      return const [];
    }
  }

  Future<String?> pickSaveFile({
    String? suggestedName,
    String? defaultExt,
    String? filterName,
    String? filterSpec,
  }) async {
    if (kIsWeb) return null;
    try {
      final raw = await _channel.invokeMethod<String>('pickSaveFile', {
        if (suggestedName != null && suggestedName.isNotEmpty)
          'suggestedName': suggestedName,
        if (defaultExt != null && defaultExt.isNotEmpty)
          'defaultExt': defaultExt,
        if (filterName != null && filterName.isNotEmpty)
          'filterName': filterName,
        if (filterSpec != null && filterSpec.isNotEmpty)
          'filterSpec': filterSpec,
      });
      final trimmed = raw?.trim() ?? '';
      return trimmed.isEmpty ? null : trimmed;
    } on MissingPluginException {
      return null;
    } on PlatformException {
      return null;
    }
  }

  Future<bool> startMicCapture() async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('startMicCapture') ?? false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  Future<String> stopMicCapture() async {
    if (kIsWeb) return '';
    try {
      return await _channel.invokeMethod<String>('stopMicCapture') ?? '';
    } on MissingPluginException {
      return '';
    } on PlatformException {
      return '';
    }
  }

  Future<bool> openExternalUrl(String url) async {
    if (kIsWeb || url.trim().isEmpty) return false;
    try {
      return await _channel.invokeMethod<bool>('openExternalUrl', {
            'url': url.trim(),
          }) ??
          false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }
}
