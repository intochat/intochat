import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';

const MethodChannel kHostShellChannel = MethodChannel('intochat.os/host_shell');

class DesktopWindowBridge {
  const DesktopWindowBridge([this._channel = kHostShellChannel]);

  final MethodChannel _channel;

  Future<bool> openWindow({
    required String appId,
    required String title,
    required String uri,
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

  static int _nextChatInstance = 1;

  Future<bool> openNewChatWindow({
    required String brainId,
    int? instanceIndex,
  }) {
    final idx = instanceIndex ?? _nextChatInstance++;
    return openWindow(
      appId: 'chat-$idx',
      title: 'IntoChat · Chat',
      uri: '$brainId/apps/ino',
    );
  }

  Future<bool> focusWindow(String appId) async {
    if (kIsWeb) return false;
    try {
      return await _channel.invokeMethod<bool>('focusNativeWindow', {
            'appId': appId,
          }) ??
          false;
    } on MissingPluginException {
      return false;
    } on PlatformException {
      return false;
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
