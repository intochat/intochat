import 'dart:async';
import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

import 'package:intochat_os_flutter_shell/controls/feedback/ic_banner.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/shell/tray_flyout_screen.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

final class _FakeWatchableRepo implements WatchableScreenRepository {
  _FakeWatchableRepo(this._initial);

  final PublishedScreenView _initial;
  final StreamController<PublishedScreenView> controller =
      StreamController<PublishedScreenView>.broadcast();
  final List<UiCommand> dispatched = [];

  @override
  Future<PublishedScreenView> readScreen(String appId) async => _initial;

  @override
  Future<PublishedScreenView> readChildScreen(
    String parentAppId,
    String childPath,
  ) async => _initial;

  @override
  Future<void> dispatch(String appId, UiCommand command) async {
    dispatched.add(command);
  }

  @override
  Stream<PublishedScreenView> watchScreen(String appId) => controller.stream;

  @override
  Stream<PublishedScreenView> watchChildScreen(
    String parentAppId,
    String childPath,
  ) => controller.stream;
}

void main() {
  testWidgets('ScreenViewModel applies live SSE pushed views without refetch', (
    tester,
  ) async {
    const initial = PublishedScreenView(
      title: 'IntoChat',
      generation: 1,
      root: ColumnUiNode(
        children: [HeadingUiNode(value: 'Initial Turn', level: 2)],
        gap: 8,
        padding: 8,
      ),
    );
    final repo = _FakeWatchableRepo(initial);
    addTearDown(repo.controller.close);

    await tester.pumpWidget(
      IcRootApp(
        title: 'Test',
        home: NeuronWindowScreen(appId: 'ino', repository: repo),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('Initial Turn'), findsOneWidget);

    repo.controller.add(
      const PublishedScreenView(
        title: 'IntoChat',
        generation: 2,
        root: ColumnUiNode(
          children: [HeadingUiNode(value: 'Streamed Token Update', level: 2)],
          gap: 8,
          padding: 8,
        ),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('Streamed Token Update'), findsOneWidget);
  });

  testWidgets('TrayFlyoutScreen renders dynamic DesktopAppTile entries', (
    tester,
  ) async {
    String? launched;
    await tester.pumpWidget(
      IcRootApp(
        title: 'Tray',
        home: TrayFlyoutScreen(
          apps: const [
            DesktopAppTile(id: 'notes', title: 'Notes', icon: 'file-text'),
            DesktopAppTile(id: 'tasks', title: 'Tasks', icon: 'check-square'),
          ],
          onLaunchApp: (cmd) => launched = cmd,
          onOpenSettings: () {},
          onQuit: () {},
          onDismiss: () {},
        ),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('Notes'), findsOneWidget);
    expect(find.text('Tasks'), findsOneWidget);
    await tester.tap(find.text('Notes'));
    await tester.pump();
    expect(launched, '/open notes');
  });

  testWidgets(
    'NeuronWindowScreen shows dismissible banner on dispatch error without unloading view',
    (tester) async {
      const initial = PublishedScreenView(
        title: 'IntoChat',
        generation: 1,
        root: ColumnUiNode(
          children: [
            HeadingUiNode(value: 'Loaded Chat', level: 2),
            ButtonUiNode(
              key: 'btn:send',
              label: 'Send',
              tone: IcButtonTone.primary,
              enabled: true,
              loading: false,
              command: UiCommand(target: '.', signal: 'chat.screen.send'),
            ),
          ],
          gap: 8,
          padding: 8,
        ),
      );
      final repo = _FailingDispatchRepo(initial);

      await tester.pumpWidget(
        IcRootApp(
          title: 'Test',
          home: NeuronWindowScreen(appId: 'ino', repository: repo),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('Loaded Chat'), findsOneWidget);

      await tester.tap(find.text('Send'));
      await tester.pumpAndSettle();

      expect(find.text('Loaded Chat'), findsOneWidget);
      expect(find.text('Could not load ino'), findsNothing);
      expect(find.byType(IcBanner), findsOneWidget);
      expect(find.text('Action failed'), findsOneWidget);
      expect(find.textContaining('HTTP 400'), findsNothing);
      expect(
        find.text("Couldn't complete that action. Nothing changed. Bad value."),
        findsOneWidget,
      );

      await tester.tap(find.text('Details'));
      await tester.pumpAndSettle();
      expect(find.text('Technical details'), findsOneWidget);
      expect(
        find.textContaining(
          'Act chat.screen.send failed with HTTP 400: bad value',
        ),
        findsOneWidget,
      );
    },
  );

  test(
    'KernelClient.dispatchScreenAct includes server JSON error detail',
    () async {
      final mockHttp = MockClient(
        (request) async => http.Response(
          jsonEncode({'error': 'A view command already declares value.'}),
          400,
          headers: {'content-type': 'application/json'},
        ),
      );
      final client = KernelClient(
        baseUri: Uri.parse('http://localhost:5310'),
        httpClient: mockHttp,
        autoAuthenticate: false,
      );
      addTearDown(client.dispose);

      await expectLater(
        () => client.dispatchScreenAct(
          appId: 'ino',
          target: '.',
          signal: 'chat.screen.send',
          value: 'hello',
        ),
        throwsA(
          isA<StateError>().having(
            (e) => e.message,
            'message',
            'Act chat.screen.send failed with HTTP 400: A view command already declares value.',
          ),
        ),
      );
    },
  );

  test('KernelClient.watchWorkspaceEvents yields window-open SSE events', () async {
    final mockHttp = MockClient.streaming((request, _) async {
      expect(request.url.path, '/brains/local/workspace/events');
      final ssePayload =
          'event: window-open\n'
          'id: 1\n'
          'data: {"appId":"gridcraft","documentPath":"C:\\\\Users\\\\test\\\\Book1.xlsx","popOut":true}\n\n';
      return http.StreamedResponse(
        Stream<List<int>>.fromIterable([utf8.encode(ssePayload)]),
        200,
        headers: {'content-type': 'text/event-stream'},
      );
    });
    final client = KernelClient(
      baseUri: Uri.parse('http://localhost:5310'),
      httpClient: mockHttp,
      autoAuthenticate: false,
    );
    addTearDown(client.dispose);

    final first = await client.watchWorkspaceEvents().first;
    expect(first['appId'], 'gridcraft');
    expect(first['documentPath'], r'C:\Users\test\Book1.xlsx');
    expect(first['popOut'], isTrue);
  });

  test('KernelClient opens each event stream at its own brain route', () async {
    final opened = <String>[];
    final client = KernelClient(
      baseUri: Uri.parse('http://127.0.0.1:5310/'),
      autoAuthenticate: false,
      httpClient: MockClient.streaming((request, _) async {
        opened.add(request.url.path);
        return http.StreamedResponse(
          Stream.value(utf8.encode('event: view\ndata: {"generation":1}\n\n')),
          200,
          headers: {'content-type': 'text/event-stream'},
        );
      }),
    )..brainId = 'my brain';
    addTearDown(client.dispose);

    for (final events in [
      client.watchScreenView('a/b'),
      client.watchWorkspaceEvents(),
      client.watchChildScreenView('ino', 'composer/main'),
    ]) {
      expect(await events.first, {'generation': 1, 'event': 'view'});
    }

    expect(opened, [
      '/brains/my%20brain/apps/a%2Fb/events',
      '/brains/my%20brain/workspace/events',
      '/brains/my%20brain/apps/ino/children/composer/main/events',
    ]);
  });
}

final class _FailingDispatchRepo implements ScreenRepository {
  _FailingDispatchRepo(this._initial);

  final PublishedScreenView _initial;

  @override
  Future<PublishedScreenView> readScreen(String appId) async => _initial;

  @override
  Future<PublishedScreenView> readChildScreen(
    String parentAppId,
    String childPath,
  ) async => _initial;

  @override
  Future<void> dispatch(String appId, UiCommand command) async {
    throw StateError('Act ${command.signal} failed with HTTP 400: bad value');
  }
}
