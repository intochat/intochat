import 'package:intochat_os_flutter_shell/host/desktop_window_bridge.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/workspace/workspace_app.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../application_fixture.dart';

void main() {
  testWidgets(
    'settings opens the Settings pane from account menu and settings activation',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.reset);
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(kHostShellChannel, (call) async => false);
      addTearDown(
        () => TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(kHostShellChannel, null),
      );

      final fixture = await ApplicationFixture.start(tester);
      const path = '/brains/brain-1/apps/settings/request';
      await fixture.menu('Settings');
      await tester.pumpAndSettle();
      expect(
        find.byKey(const ValueKey('host-workspace-split-pane')),
        findsOneWidget,
      );
      await fixture.appState.activateAction(const {'kind': 'settings'});
      await tester.pumpAndSettle();
      expect(fixture.server.requestsTo(path).single.body, {
        'operation': 'open',
        'input': '',
      });
      await fixture.dispose();
    },
  );
  test('a settings activation opens the Settings app on its tab', () {
    expect(
      settingsActivation({'kind': 'settings', 'brainId': 'b', 'tab': 'keys'}),
      {
        'kind': 'workspace',
        'brainId': 'b',
        'application': 'settings',
        'operation': 'open',
        'input': 'keys',
      },
    );
    expect(settingsActivation({'kind': 'settings'}), {
      'kind': 'workspace',
      'application': 'settings',
      'operation': 'open',
      'input': '',
    });
  });
  testWidgets('connections activation reaches the settings connections tab', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(1280, 800);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);

    final fixture = await ApplicationFixture.start(tester);
    await fixture.appState.activateAction(const {'kind': 'connections'});
    await tester.pumpAndSettle();
    expect(
      fixture.server
          .requestsTo('/brains/brain-1/apps/settings/request')
          .last
          .body,
      {'operation': 'open', 'input': 'connections'},
    );
    await fixture.dispose();
  });
  testWidgets('sign out invokes the authenticated shell callback', (
    tester,
  ) async {
    var switches = 0;
    final fixture = await ApplicationFixture.start(
      tester,
      onSwitchAccount: () async {
        switches++;
      },
    );
    await fixture.menu('Sign out');
    expect(switches, 1);
    await fixture.dispose();
  });
  testWidgets('new workspace uses the server allocated brain', (tester) async {
    final fixture = await ApplicationFixture.start(tester);
    final created = await fixture.client.createWorkspace();
    await fixture.appState.activateAction({
      'kind': 'workspace',
      'brainId': created,
      'application': 'ino',
      'operation': 'open',
    });
    await tester.pumpAndSettle();
    expect(fixture.space.brain, 'created-brain');
    expect(fixture.server.requestsTo('/identity/brains').first.body, isEmpty);
    await fixture.dispose();
  });
}
