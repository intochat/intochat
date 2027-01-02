import 'dart:async';
import 'dart:convert';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/shell/intochat_app.dart';

const _channel = MethodChannel('intochat.os/host_shell');

final class _Shell {
  _Shell(this.tester, {required this.hostOpensWindows});

  final WidgetTester tester;
  final bool hostOpensWindows;
  final StreamController<List<int>> _workspace = StreamController<List<int>>();
  final StreamController<List<int>> _silent =
      StreamController<List<int>>.broadcast();
  final List<Map<Object?, Object?>> opened = [];
  final List<Map<String, dynamic>> acts = [];
  bool refuseActs = false;

  Future<void> start({String? windowApp}) async {
    tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(_channel, (
      call,
    ) async {
      if (call.method != 'openNativeWindow') return null;
      opened.add(call.arguments as Map<Object?, Object?>);
      return hostOpensWindows;
    });
    final client = KernelClient(
      baseUri: Uri.parse('http://127.0.0.1:5310/'),
      autoAuthenticate: false,
      httpClient: MockClient.streaming(_answer),
    );
    await tester.pumpWidget(
      IntoChatApp(kernelClient: client, windowAppOverride: windowApp),
    );
    await settle();
    addTearDown(() async {
      tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
        _channel,
        null,
      );
      await client.dispose();
      unawaited(_workspace.close());
      unawaited(_silent.close());
    });
  }

  Future<http.StreamedResponse> _answer(
    http.BaseRequest request,
    http.ByteStream body,
  ) async {
    final path = request.url.path;
    if (path.endsWith('/workspace/events')) {
      return http.StreamedResponse(_workspace.stream, 200);
    }
    if (path.endsWith('/events')) {
      return http.StreamedResponse(_silent.stream, 200);
    }
    if (path.endsWith('/act')) {
      acts.add(jsonDecode(await body.bytesToString()) as Map<String, dynamic>);
      if (refuseActs) {
        return http.StreamedResponse(
          Stream.value(utf8.encode('{"error":"Busy."}')),
          503,
        );
      }
      return _json({'delivered': true});
    }
    if (path.endsWith('/view')) {
      return _json({
        'alias': 'app.test',
        'generation': 1,
        'view': {
          'title': 'Test',
          'root': {'kind': 'text', 'value': 'ready'},
        },
      });
    }
    return _json(const {});
  }

  static http.StreamedResponse _json(Map<String, Object?> value) =>
      http.StreamedResponse(Stream.value(utf8.encode(jsonEncode(value))), 200);

  Future<void> askToOpen(String appId) async {
    final event = jsonEncode({
      'appId': appId,
      'documentPath': null,
      'popOut': true,
    });
    _workspace.add(utf8.encode('event: window-open\nid: 1\ndata: $event\n\n'));
    await settle();
  }

  Future<void> sendHostCommand(String command) async {
    await tester.binding.defaultBinaryMessenger.handlePlatformMessage(
      _channel.name,
      const StandardMethodCodec().encodeMethodCall(
        MethodCall('onHostCommand', {'command': command}),
      ),
      (_) {},
    );
    await settle();
  }

  Future<void> settle() async {
    for (var i = 0; i < 10; i++) {
      await tester.pump(const Duration(milliseconds: 10));
    }
  }

  List<Object?> get selectedPanes => [
    for (final act in acts)
      if (act['signal'] == 'settings.select-pane')
        (act['args'] as Map<String, dynamic>)['pane'],
  ];

  Future<void> close() async {
    await tester.pumpWidget(const SizedBox());
    await tester.pump(const Duration(seconds: 30));
  }
}

void main() {
  testWidgets('a kernel request for settings/ai opens the Settings window on '
      'the AI pane', (tester) async {
    final shell = _Shell(tester, hostOpensWindows: true);
    await shell.start();

    await shell.askToOpen('settings/ai');

    expect(shell.opened, hasLength(1));
    expect(shell.opened.single['appId'], 'settings');
    expect(shell.opened.single['uri'], 'settings/ai');
    expect(shell.opened.single['title'], 'IntoChat Settings');
    await shell.close();
  });

  testWidgets('without native windows Settings docks on the AI pane, also when '
      'it is already docked', (tester) async {
    final shell = _Shell(tester, hostOpensWindows: false);
    await shell.start();

    await shell.askToOpen('settings/files');
    expect(find.text('IntoChat Settings'), findsOneWidget);
    expect(shell.selectedPanes, ['files']);

    await shell.askToOpen('settings/ai');
    expect(find.text('IntoChat Settings'), findsOneWidget);
    expect(shell.selectedPanes, ['files', 'ai']);
    await shell.close();
  });

  testWidgets('an open Settings window goes to the pane it is asked for', (
    tester,
  ) async {
    final shell = _Shell(tester, hostOpensWindows: true);
    await shell.start(windowApp: 'settings');
    expect(shell.selectedPanes, isEmpty);

    await shell.sendHostCommand('openDocument:settings/ai');

    expect(shell.selectedPanes, ['ai']);
    await shell.close();
  });

  testWidgets('a pane the kernel refuses is reported in an open Settings '
      'window, and the person can try again', (tester) async {
    final shell = _Shell(tester, hostOpensWindows: true);
    await shell.start(windowApp: 'settings');
    shell.refuseActs = true;

    await shell.sendHostCommand('openDocument:settings/ai');
    expect(tester.takeException(), isNull);
    expect(find.text('Action failed'), findsOneWidget);

    shell.refuseActs = false;
    await tester.tap(find.text('Try again'));
    await shell.settle();
    expect(find.text('Action failed'), findsNothing);
    expect(shell.selectedPanes, ['ai', 'ai']);
    await shell.close();
  });

  testWidgets('a pane the kernel refuses is reported in docked Settings', (
    tester,
  ) async {
    final shell = _Shell(tester, hostOpensWindows: false);
    await shell.start();
    await shell.askToOpen('settings/files');
    shell.refuseActs = true;

    await shell.askToOpen('settings/ai');
    expect(tester.takeException(), isNull);
    expect(find.text('Action failed'), findsOneWidget);
    await shell.close();
  });

  testWidgets('asking twice for the same pane selects it twice', (
    tester,
  ) async {
    final shell = _Shell(tester, hostOpensWindows: false);
    await shell.start();
    await shell.askToOpen('settings/ai');
    await shell.askToOpen('settings/ai');
    expect(shell.selectedPanes, ['ai', 'ai']);
    await shell.close();
  });
}
