import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';

const MethodChannel kHostShellChannel = MethodChannel('intochat.os/host_shell');

final class DesktopWindowService {
  DesktopWindowService([this._channel = kHostShellChannel]);

  final MethodChannel _channel;
  void Function(String command)? _onHostCommand;

  void listenHostCommands(void Function(String command) handler) {
    _onHostCommand = handler;
    if (kIsWeb) return;
    _channel.setMethodCallHandler((call) async {
      if (call.method == 'onHostCommand') {
        final args = call.arguments;
        if (args is Map && args['command'] is String) {
          _onHostCommand?.call(args['command'] as String);
        }
      }
      return null;
    });
  }

  Future<bool> openWindow({
    required String appId,
    required String title,
    String uri = '',
  }) async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('openNativeWindow', {
            'appId': appId,
            'title': title,
            'uri': uri,
          }) ??
          false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
    }
  }

  Future<bool> openSettingsWindow({String? pane}) => openWindow(
    appId: 'settings',
    title: 'IntoChat Settings',
    uri: pane != null && pane.isNotEmpty ? 'settings/$pane' : '',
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
}
