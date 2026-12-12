import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/bar/app_brain_popover.dart';
import 'package:intochat_os_flutter_shell/desktop/launcher/desktop_brain_topology.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

SmartAppTileSpec _app(String id, String category) => SmartAppTileSpec(
  id: id,
  name: id,
  icon: Icons.apps,
  color: Colors.blue,
  neuronUri: 'local/apps/$id',
  category: category,
);

void main() {
  test('the desktop brain is the dock apps around the core, no samples', () {
    final brain = desktopBrainTopology(
      [
        _app('ino', 'Social'),
        _app('files', 'Workspace'),
        _app('tasks', 'Workspace'),
      ],
      open: {'files'},
      working: {'tasks'},
    );

    expect(brain.nodes.map((n) => n.id), ['brain', 'ino', 'files', 'tasks']);
    expect(brain.nodes.map((n) => n.label), isNot(contains('Salesforce Sync')));
    expect(brain.synapses.where((s) => s.active).map((s) => s.toId), [
      'files',
      'tasks',
    ]);
    expect(brain.synapses.singleWhere((s) => s.toId == 'tasks').trailStep, 0);
  });

  test('25 nodes never overlap on the Fibonacci sphere', () {
    final points = [for (var i = 0; i < 25; i++) fibonacciSpherePoint(i, 25)];
    var closest = double.infinity;
    for (var i = 0; i < points.length; i++) {
      for (var j = i + 1; j < points.length; j++) {
        final (ax, ay, az) = points[i];
        final (bx, by, bz) = points[j];
        final d = math.sqrt(
          (ax - bx) * (ax - bx) + (ay - by) * (ay - by) + (az - bz) * (az - bz),
        );
        closest = math.min(closest, d);
      }
    }
    expect(closest, greaterThan(0.2));
    expect(points.any((p) => p.$3 != 0), isTrue);
  });

  test('an app brain is scoped to that app with its open tab pulsing', () {
    final brain = appBrainTopology(
      appId: 'tasks',
      title: 'Tasks',
      neuronUri: 'local/apps/tasks',
      tabs: const [
        (key: 'board', label: 'Board', selected: true),
        (key: 'list', label: 'List', selected: false),
      ],
    );

    expect(brain.nodes.first.id, 'app:tasks');
    expect(brain.nodes.every((n) => n.id.startsWith('app:tasks')), isTrue);
    expect(brain.synapses.where((s) => s.active).map((s) => s.toId), [
      'app:tasks/view',
      'app:tasks/tab/board',
    ]);
  });

  test('a lone member sits on the sphere, never on the core', () {
    final (x, y, z) = fibonacciSpherePoint(0, 1);
    expect(math.sqrt(x * x + y * y + z * z), greaterThan(0.5));
  });

  test(
    'an app brain carries its mounted UI children and its own memory scope',
    () {
      final brain = appBrainTopology(
        appId: 'settings',
        title: 'Settings',
        neuronUri: 'neuron://local/apps/settings',
        children: const ['search', 'theme-mode'],
      );

      expect(
        brain.nodes.map((n) => n.id),
        containsAll([
          'app:settings/child/search',
          'app:settings/child/theme-mode',
          'app:settings/memory',
        ]),
      );
      expect(
        brain.nodes.singleWhere((n) => n.id == 'app:settings/memory').uri,
        'memory/apps/settings',
      );
      expect(
        appBrainInvariants('settings', brain).where((r) => !r.holds),
        isEmpty,
      );
    },
  );

  test('an app brain with only its view still keeps every invariant', () {
    final brain = appBrainTopology(
      appId: 'usage',
      title: 'Usage',
      neuronUri: 'neuron://local/apps/usage',
    );
    expect(appBrainInvariants('usage', brain).every((r) => r.holds), isTrue);
  });

  test('live child neurons are counted per app and leave on unmount', () async {
    final live = LiveChildNeurons.instance..clear();
    live.mount('local/apps/settings', 'search');
    live.mount('neuron://local/apps/settings/view', 'search');
    live.mount('app.tasks', 'board');
    expect(live.childrenOf('settings'), ['search']);
    expect(live.childrenOf('tasks'), ['board']);

    live.unmount('local/apps/settings', 'search');
    expect(live.childrenOf('settings'), ['search']);
    live.unmount('neuron://local/apps/settings/view', 'search');
    expect(live.childrenOf('settings'), isEmpty);
    live.clear();
  });

  test('the root of a child names its app', () {
    expect(appIdOfRoot('neuron://b/apps/tasks'), 'tasks');
    expect(appIdOfRoot('b/apps/tasks/view'), 'tasks');
    expect(appIdOfRoot('b/apps/tasks/children/board'), 'tasks');
    expect(appIdOfRoot('app.ino'), 'ino');
    expect(appIdOfRoot(''), isNull);
  });

  testWidgets('the popover shows the State & Invariants tab', (tester) async {
    await tester.pumpWidget(
      MaterialApp(
        theme: ThemeData(
          extensions: [
            UiColors.forPreset(IcStylePreset.warmPaper, dark: false),
          ],
        ),
        home: const Scaffold(
          body: AppBrainPopover(
            appId: 'tasks',
            title: 'Tasks',
            neuronUri: 'neuron://local/apps/tasks',
            children: ['board'],
          ),
        ),
      ),
    );
    await tester.tap(find.byKey(const ValueKey('app-brain-tab-invariants')));
    await tester.pump();

    expect(
      find.byKey(const ValueKey('app-brain-invariants-tasks')),
      findsOneWidget,
    );
    expect(find.text('Memory scope: memory/apps/tasks'), findsOneWidget);
    expect(find.byIcon(Icons.error_outline), findsNothing);
  });
}
