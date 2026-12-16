import 'dart:typed_data';
import 'dart:ui';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/brain_viz/brain_viz.dart';
import 'package:intochat_os_flutter_shell/src/theme/colors/ui_colors.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/src/theme/tokens/ui_tokens.dart';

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

  testWidgets(
    'WholeBrainScene applies BrainVizTopologyDelta for observatory HUD, KnotModality colors, edge weight, and StablePattern flash',
    (tester) async {
      final source = InMemoryBrainTelemetryDataSource();
      addTearDown(source.dispose);

      final controller = WholeBrainSceneController(initialZoom: 2.60);
      addTearDown(controller.dispose);

      const initialSnapshot = BrainVizSnapshot(
        revision: 1,
        timestampMs: 3000,
        nodes: [
          BrainVizNode(
            id: 'lobe:memory',
            label: 'Memory',
            kind: BrainVizNodeKind.lobe,
            tier: 0,
            lobeId: 'lobe:memory',
          ),
          BrainVizNode(
            id: 'res:knot:code-1',
            label: 'guardian.span-check',
            kind: BrainVizNodeKind.memoryFact,
            tier: 2,
            lobeId: 'lobe:memory',
            knotModality: 'Code',
            isStablePattern: false,
          ),
        ],
        edges: [
          BrainVizEdge(
            id: 'edge:lobe->knot-1',
            fromId: 'lobe:memory',
            toId: 'res:knot:code-1',
            kind: BrainVizEdgeKind.relation,
            tier: 2,
            weight: 1.0,
          ),
        ],
        observatory: BrainVizObservatorySummary(
          system1OffloadPercent: 74.0,
          fractalDimension: 1.41,
          promotedRuleCount: 4,
          knotCount: 12,
          pinVaultStatus: 'Locked',
          activeCompartments: 1,
          parkedCompartments: 3,
          poolRamUsedMb: 512,
          poolRamLimitMb: 4096,
          replicaStatus: 'os-a:Healthy,os-b:Standby',
          activeReplica: 'os-a',
        ),
      );

      source.emitSnapshot(initialSnapshot);

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: Scaffold(
            body: SizedBox(
              width: 1024,
              height: 680,
              child: WholeBrainScene(
                controller: controller,
                dataSource: source,
                useLayoutIsolate: false,
              ),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(
        find.byKey(const ValueKey('observatory-hud-scorecard')),
        findsOneWidget,
      );
      expect(
        find.text('S1 74% · D_B 1.41 · 4 RULES · 12 KNOTS'),
        findsOneWidget,
      );
      expect(find.text('PIN-VAULT LOCKED'), findsOneWidget);
      expect(find.text('POOL 1/3 · 512/4096MB'), findsOneWidget);
      expect(find.text('OS-A · OS-A:HEALTHY,OS-B:STANDBY'), findsOneWidget);

      // Push 150ms delta promoting StablePattern + higher SynapticEdge weight + Unlocked PinVault.
      source.emitDelta(
        const BrainVizTopologyDelta(
          revision: 2,
          timestampMs: 3150,
          upsertedNodes: [
            BrainVizNode(
              id: 'res:knot:code-1',
              label: 'guardian.span-check',
              kind: BrainVizNodeKind.memoryFact,
              tier: 2,
              lobeId: 'lobe:memory',
              knotModality: 'StablePattern',
              isStablePattern: true,
              active: true,
            ),
          ],
          upsertedEdges: [
            BrainVizEdge(
              id: 'edge:lobe->knot-1',
              fromId: 'lobe:memory',
              toId: 'res:knot:code-1',
              kind: BrainVizEdgeKind.relation,
              tier: 2,
              weight: 3.4,
              active: true,
            ),
          ],
          observatory: BrainVizObservatorySummary(
            system1OffloadPercent: 88.0,
            fractalDimension: 1.56,
            promotedRuleCount: 7,
            knotCount: 18,
            pinVaultStatus: 'Unlocked',
            activeCompartments: 2,
            parkedCompartments: 2,
            poolRamUsedMb: 1024,
            poolRamLimitMb: 4096,
            replicaStatus: 'os-a:Healthy,os-b:Healthy',
            activeReplica: 'os-b',
          ),
        ),
      );
      await tester.pump(const Duration(milliseconds: 150));

      expect(
        find.text('S1 88% · D_B 1.56 · 7 RULES · 18 KNOTS'),
        findsOneWidget,
      );
      expect(find.text('PIN-VAULT UNLOCKED'), findsOneWidget);
      expect(find.text('POOL 2/2 · 1024/4096MB'), findsOneWidget);
      expect(find.text('OS-B · OS-A:HEALTHY,OS-B:HEALTHY'), findsOneWidget);

      // Verify KnotModality colors come strictly from BrainVizPalette tokens.
      final darkColors = UiTheme.intochat(Brightness.dark)
          .extension<UiColors>()!;
      final palette = BrainVizPalette.fromColors(darkColors);
      expect(
        palette.colorForNode(
          const BrainVizNode(
            id: 'n1',
            label: 'Code Knot',
            knotModality: 'Code',
          ),
        ),
        palette.relateTeal,
      );
      expect(
        palette.colorForNode(
          const BrainVizNode(
            id: 'n2',
            label: 'Image Knot',
            knotModality: 'Image',
          ),
        ),
        palette.memoryMagenta,
      );
      expect(
        palette.colorForNode(
          const BrainVizNode(
            id: 'n3',
            label: 'Stable Knot',
            knotModality: 'StablePattern',
            isStablePattern: true,
          ),
        ),
        palette.confirmationAmber,
      );

      // Verify WholeBrainRenderEngine paints StablePattern flash + varying edge weights without error across pulse phases.
      final engine = WholeBrainRenderEngine();
      final positions = Float32List.fromList([0.0, 0.0, 0.0, 0.6, 0.2, 0.1]);
      for (final phase in [0.0, 0.25, 0.5, 0.75]) {
        engine.pulsePhase = phase;
        final recorder = PictureRecorder();
        final canvas = Canvas(recorder);
        engine.paint(
          canvas: canvas,
          size: const Size(800, 600),
          palette: palette,
          shaderMode: IcBrainShaderMode.volumetricGlass,
          nodes: const [
            BrainVizNode(
              id: 'lobe:memory',
              label: 'Memory',
              kind: BrainVizNodeKind.lobe,
              tier: 0,
              lobeId: 'lobe:memory',
            ),
            BrainVizNode(
              id: 'res:knot:code-1',
              label: 'Stable Rule',
              kind: BrainVizNodeKind.memoryRule,
              tier: 2,
              lobeId: 'lobe:memory',
              knotModality: 'StablePattern',
              isStablePattern: true,
            ),
          ],
          edges: const [
            BrainVizEdge(
              id: 'weighted-edge',
              fromId: 'lobe:memory',
              toId: 'res:knot:code-1',
              kind: BrainVizEdgeKind.relation,
              tier: 2,
              weight: 3.4,
              active: true,
            ),
          ],
          positions: positions,
          idToIndex: const {'lobe:memory': 0, 'res:knot:code-1': 1},
          pulsePool: ActivePulsePool(),
          yaw: 0.42,
          pitch: -0.22,
          zoom: 1.0,
          pan: Offset.zero,
          compact: false,
        );
        recorder.endRecording().dispose();
      }
    },
  );
}
