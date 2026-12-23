import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/host/desktop_window_bridge.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('DesktopWindowBridge', () {
    const testChannel = MethodChannel('intochat.os/host_shell_bridge_test');

    tearDown(() {
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(testChannel, null);
    });

    test(
      'forwards openWindow, focusWindow, and closeWindow over MethodChannel',
      () async {
        final calls = <MethodCall>[];
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(testChannel, (call) async {
              calls.add(call);
              return true;
            });

        const bridge = DesktopWindowBridge(testChannel);
        expect(
          await bridge.openWindow(
            appId: 'gridcraft',
            title: 'GridCraft',
            uri: 'local/apps/gridcraft',
          ),
          isTrue,
        );
        expect(await bridge.focusWindow('gridcraft'), isTrue);
        await bridge.closeWindow('gridcraft');

        expect(calls.map((c) => c.method), [
          'openNativeWindow',
          'focusNativeWindow',
          'closeNativeWindow',
        ]);
      },
    );

    test(
      'returns false safely when no native runner handler is registered',
      () async {
        const bridge = DesktopWindowBridge(testChannel);
        expect(
          await bridge.openWindow(
            appId: 'settings',
            title: 'Settings',
            uri: 'local/apps/settings',
          ),
          isFalse,
        );
        expect(await bridge.focusWindow('settings'), isFalse);
        await bridge.closeWindow('settings');
      },
    );
  });
}
