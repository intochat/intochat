import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/app_brain_popover.dart';
import 'package:intochat_os_flutter_shell/desktop/smart_desktop.dart';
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
}
