import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

Map<String, dynamic> button(String key) => {
  'kind': 'button',
  'key': key,
  'label': key,
  'command': {'target': '.', 'signal': 'creator.select'},
};

final sample = BrainSceneNode.fromJson(_json);

final _json = <String, dynamic>{
  'kind': 'brainScene',
  'select': {'target': '.', 'signal': 'creator.select'},
  'nodes': [
    {
      'id': 'ada/notes/default',
      'label': 'notes',
      'uri': 'neuron://ada/notes/default',
      'kind': 'unit',
      'x': 0,
      'y': 0,
      'z': 0,
      'select': button('node:ada/notes/default'),
    },
    {
      'id': 'draft:weather',
      'label': 'weather',
      'uri': 'neuron://draft:weather',
      'kind': 'draft',
      'x': 300,
      'y': 0,
      'z': 0,
      'status': 'building',
      'select': button('node:draft:weather'),
    },
  ],
  'synapses': [
    {'fromId': '*', 'toId': 'ada/notes/default', 'signalLabel': 'note.added'},
    {'fromId': '*', 'toId': 'gone', 'signalLabel': 'x'},
  ],
};

void main() {
  test('nodes become spheres and edges lines', () {
    final scene = brainSceneState(sample).definition.nodes;
    final spheres = scene.where((n) => n.type == 'sphere').toList();
    expect(spheres.map((n) => n.id), ['ada/notes/default', 'draft:weather']);
    expect(spheres.last.parameters.containsKey('state'), isFalse);
    expect(spheres.last.style, '#CE93D8');
    expect(spheres.last.transform.opacity, .5);
    final lines = scene.where((n) => n.type == 'path').toList();
    expect(lines.single.id, 'edge:*→ada/notes/default:note.added');
  });

  testWidgets('a tap on a node, an edge or a pulse selects it', (tester) async {
    final events = <Map<String, dynamic>>[];
    final tail = StreamController<List<JournalTailSignal>>();
    final ctx = NodeContext(
      view: 'local/apps/creator/view',
      send: (event) async {
        events.add(event.toJson());
        return null;
      },
    );
    await tester.pumpWidget(
      MaterialApp(
        home: SizedBox(
          height: 400,
          child: BrainSceneView(node: sample, ctx: ctx, signals: tail.stream),
        ),
      ),
    );
    await tester.pump();
    final state = tester.state<BrainSceneViewState>(
      find.byType(BrainSceneView),
    );
    state.game.simulateTap('ada/notes/default');
    state.game.simulateTap('edge:*→ada/notes/default:note.added');
    tail.add([
      JournalTailSignal(
        seq: 1,
        publisher: 'ada/x/default',
        alias: 'note.added',
        at: DateTime.utc(2026),
        traceId: 'tr',
      ),
    ]);
    await tester.pump();
    expect(state.pulses.pulses, hasLength(1));
    final pulse = state.game.world.children
        .whereType<SignalPulseComponent>()
        .single;
    pulse.onTap!(pulse.pulse.key);
    await tester.pump();
    // An edge or a pulse is not a node of the view: the scene's own select command carries its key as the value.
    expect(events.map((e) => [e['signal'], e['value']]), [
      ['creator.select', null],
      ['creator.select', 'edge:*→ada/notes/default:note.added'],
      ['creator.select', 'pulse:tr'],
    ]);
    await tester.pump(const Duration(seconds: 1));
    await tail.close();
    await tester.pumpWidget(const SizedBox());
  });

  testWidgets(
    'equal snapshots lay out once and a torn-down scene keeps no pulses',
    (tester) async {
      final tail = StreamController<List<JournalTailSignal>>.broadcast();
      Widget host(BrainSceneNode node) => MaterialApp(
        home: SizedBox(
          height: 400,
          child: BrainSceneView(
            node: node,
            ctx: const NodeContext(view: 'v'),
            signals: tail.stream,
          ),
        ),
      );
      await tester.pumpWidget(host(sample));
      final state = tester.state<BrainSceneViewState>(
        find.byType(BrainSceneView),
      );
      await tester.pumpWidget(host(BrainSceneNode.fromJson(_json)));
      expect(state.layouts, 1);
      tail.add([
        JournalTailSignal(
          seq: 1,
          publisher: 'p',
          alias: 'note.added',
          at: DateTime.utc(2026),
          traceId: 't',
        ),
      ]);
      await tester.pump();
      expect(state.pulses.pulses, hasLength(1));
      await tester.pumpWidget(const SizedBox());
      expect(state.pulses.pulses, isEmpty);
      tail.add([
        JournalTailSignal(
          seq: 2,
          publisher: 'p',
          alias: 'note.added',
          at: DateTime.utc(2026),
          traceId: 'u',
        ),
      ]);
      await tester.pump();
      expect(state.pulses.pulses, isEmpty);
      await tail.close();
    },
  );

  test('3D perspective projects Z depth with scale, opacity attenuation, and Z-sorted order', () {
    final scene3d = BrainSceneNode.fromJson({
      'kind': 'brainScene',
      'nodes': [
        {
          'id': 'near',
          'label': 'near-script',
          'uri': 'neuron://local/script/near',
          'kind': 'script',
          'x': 120,
          'y': 0,
          'z': 300,
        },
        {
          'id': 'far',
          'label': 'far-control',
          'uri': 'neuron://local/control.button/far',
          'kind': 'control',
          'x': 120,
          'y': 0,
          'z': -300,
        },
      ],
      'synapses': [
        {'fromId': 'far', 'toId': 'near', 'signalLabel': 'control.clicked'},
      ],
    });

    final nodes = brainSceneState(scene3d).definition.nodes;
    final spheres = nodes.where((n) => n.type == 'sphere').toList();

    // Painter's algorithm: far node is drawn before near node.
    expect(spheres.map((n) => n.id), ['far', 'near']);
    final far = spheres.first;
    final near = spheres.last;

    // Near node has larger perspective scale, higher z-order, greater screen X spread, and full opacity.
    expect(near.transform.scale, greaterThan(far.transform.scale));
    expect(near.transform.z, greaterThan(far.transform.z));
    expect(near.transform.x, greaterThan(far.transform.x));
    expect(near.transform.opacity, greaterThan(far.transform.opacity));

    // Orbiting by 180 degrees (pi radians yaw) swaps which node is closer to the camera!
    final orbited = const BrainCamera3D().orbit(deltaYaw: 3.141592653589793);
    final orbitedSpheres = brainSceneState(
      scene3d,
      camera: orbited,
    ).definition.nodes.where((n) => n.type == 'sphere').toList();
    expect(orbitedSpheres.map((n) => n.id), ['near', 'far']);
  });
}
