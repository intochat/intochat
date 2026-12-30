import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  const channel = MethodChannel('intochat.os/host_shell');

  tearDown(() {
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(channel, null);
  });

  test(
    'DesktopWindowService.pickSaveFile forwards suggestedName and filter',
    () async {
      MethodCall? captured;
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(channel, (call) async {
            captured = call;
            return r'E:\intochat\intochat\design\IntoChat.figcraft';
          });

      final svc = DesktopWindowService();
      final path = await svc.pickSaveFile(
        suggestedName: 'IntoChat.figcraft',
        defaultExt: 'figcraft',
        filterName: 'FigCraft Documents (*.figcraft)',
        filterSpec: '*.figcraft',
      );

      expect(path, r'E:\intochat\intochat\design\IntoChat.figcraft');
      expect(captured?.method, 'pickSaveFile');
      final args = captured?.arguments as Map<dynamic, dynamic>;
      expect(args['suggestedName'], 'IntoChat.figcraft');
      expect(args['defaultExt'], 'figcraft');
      expect(args['filterSpec'], '*.figcraft');
    },
  );
}
