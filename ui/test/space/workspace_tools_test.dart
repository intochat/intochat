import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/workspace/compute_usage_panel.dart';
import 'package:intochat_os_flutter_shell/workspace/workspace_app.dart';
import 'package:intochat_os_flutter_shell/connections/connect_window.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../application_fixture.dart';

void main() {
  testWidgets(
    'settings opens the Settings app and profile keeps preferences reachable',
    (tester) async {
      final fixture = await ApplicationFixture.start(tester);
      const path = '/brains/brain-1/apps/settings/request';
      if (find.byTooltip('Settings').evaluate().isEmpty) {
        await tester.tap(find.byKey(const ValueKey('ui_nav_item_you')));
        await tester.pumpAndSettle();
        await tester.tap(find.text('Settings'));
      } else {
        await tester.tap(find.byTooltip('Settings'));
      }
      await tester.pumpAndSettle();
      expect(fixture.server.requestsTo(path).single.body, {
        'operation': 'open',
        'input': '',
      });
      await fixture.menu('Settings');
      expect(fixture.server.requestsTo(path), hasLength(2));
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
  testWidgets('connections activation and OsBar compute remain reachable', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(1280, 800);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);

    final fixture = await ApplicationFixture.start(tester);
    await fixture.appState.activateAction(const {'kind': 'connections'});
    await tester.pumpAndSettle();
    expect(find.byType(ConnectWindow), findsOneWidget);
    Navigator.of(tester.element(find.byType(ConnectWindow))).pop();
    await tester.pumpAndSettle();
    await fixture.openCompute();
    expect(find.byType(ComputeUsagePanel), findsOneWidget);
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
