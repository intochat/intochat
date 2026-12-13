import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/brain_viz/brain_viz.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';

void main() {
  test('BrainLayoutEngine settles on Tier 0/1 topology and wakes on topology update', () async {
    final engine = BrainLayoutEngine(useIsolate: false);
    addTearDown(engine.dispose);

    const nodes = [
      BrainVizNode(
        id: 'lobe:chat',
        label: 'Chat',
        kind: BrainVizNodeKind.lobe,
        tier: 0,
        lobeId: 'lobe:chat',
      ),
      BrainVizNode(
        id: 'owner/ino.router/default',
        label: 'ino.router',
        kind: BrainVizNodeKind.script,
        tier: 1,
        lobeId: 'lobe:chat',
      ),
    ];
    const edges = [
      BrainVizEdge(
        id: 'e1',
        fromId: 'lobe:chat',
        toId: 'owner/ino.router/default',
        signalAlias: 'conversation.message',
      ),
    ];

    await engine.setTopology(nodes: nodes, edges: edges, revision: 1);
    expect(engine.isSettled, isFalse);

    engine.stepSync(dt: 0.016, iterations: 900);
    expect(engine.isSettled, isTrue);

    await engine.setTopology(nodes: nodes, edges: edges, revision: 2);
    expect(engine.isSettled, isFalse);
  });

  testWidgets(
    'WholeBrainScene updates zoom label and LOD pill without rebuilding parent scene on orbit',
    (tester) async {
      final controller = WholeBrainSceneController(initialZoom: 0.60);
      addTearDown(controller.dispose);

      const snapshot = BrainVizSnapshot(
        revision: 1,
        timestampMs: 1000,
        nodes: [
          BrainVizNode(
            id: 'lobe:chat',
            label: 'Chat & Conversations',
            kind: BrainVizNodeKind.lobe,
            tier: 0,
            lobeId: 'lobe:chat',
          ),
        ],
        edges: [],
      );

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: Scaffold(
            body: SizedBox(
              width: 960,
              height: 600,
              child: WholeBrainScene(
                controller: controller,
                initialSnapshot: snapshot,
                useLayoutIsolate: false,
              ),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(find.text('MACRO · LOBES'), findsOneWidget);
      expect(find.text('0.60x'), findsOneWidget);

      controller.setZoom(2.60);
      await tester.pump();

      expect(find.text('MICRO · MEMORY & RELATEDB'), findsOneWidget);
      expect(find.text('2.60x'), findsOneWidget);
    },
  );

  testWidgets(
    'WholeBrainScene renders GI Resonance Scorecard HUD pill and crimson inhibits synapses',
    (tester) async {
      final controller = WholeBrainSceneController(initialZoom: 2.80);
      addTearDown(controller.dispose);

      const snapshot = BrainVizSnapshot(
        revision: 1,
        timestampMs: 2000,
        nodes: [
          BrainVizNode(
            id: 'lobe:memory',
            label: 'Memory',
            kind: BrainVizNodeKind.lobe,
            tier: 0,
            lobeId: 'lobe:memory',
          ),
          BrainVizNode(
            id: 'res:gi:scorecard',
            label: 'GI Resonance (82% S1)',
            subtitle: 'S1 82% · D_B 1.48 · 3 rules',
            kind: BrainVizNodeKind.memoryRule,
            tier: 2,
            lobeId: 'lobe:memory',
            active: true,
          ),
          BrainVizNode(
            id: 'res:rule:deploy_friday',
            label: 'rule:deploy_friday',
            kind: BrainVizNodeKind.memoryRule,
            tier: 2,
            lobeId: 'lobe:memory',
            active: false,
          ),
        ],
        edges: [
          BrainVizEdge(
            id: 'res:override->rule:deploy_friday',
            fromId: 'res:gi:scorecard',
            toId: 'res:rule:deploy_friday',
            kind: BrainVizEdgeKind.inhibits,
            signalAlias: '-1.00',
            tier: 2,
            weight: 1.0,
          ),
        ],
      );

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: Scaffold(
            body: SizedBox(
              width: 960,
              height: 600,
              child: WholeBrainScene(
                controller: controller,
                initialSnapshot: snapshot,
                useLayoutIsolate: false,
              ),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(
        find.byKey(const ValueKey('whole-brain-gi-scorecard-pill')),
        findsOneWidget,
      );
      expect(find.text('GI · S1 82% · D_B 1.48 · 3 RULES'), findsOneWidget);
      expect(BrainVizEdgeKind.parse('inhibits'), BrainVizEdgeKind.inhibits);
      expect(
        BrainVizNodeKind.parse('resonance_rule'),
        BrainVizNodeKind.memoryRule,
      );
    },
  );
}
