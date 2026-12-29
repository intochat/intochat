import 'dart:async';

import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/shell/tray_flyout_screen.dart';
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
}
