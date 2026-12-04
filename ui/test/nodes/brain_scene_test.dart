import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  testWidgets(
    'BrainSceneView renders native 2D layered DAG nodes without Flame',
    (tester) async {
      const scene = BrainSceneNode(
        nodes: [
          BrainGraphNode(
            id: 's0',
            label: 'Initial',
            uri: 'state://app/s0',
            kind: 'initial',
            x: 0,
            y: 0,
            z: 0,
            status: 'done',
            subtitle: 'depth 0',
            select: null,
          ),
          BrainGraphNode(
            id: 's1',
            label: 'Running',
            uri: 'state://app/s1',
            kind: 'state',
            x: 240,
            y: 0,
            z: 0,
            status: 'idle',
            subtitle: 'depth 1',
            select: null,
          ),
        ],
        synapses: [
          BrainGraphSynapse(
            fromId: 's0',
            toId: 's1',
            signalLabel: 'start',
            active: true,
          ),
        ],
        selectedId: 's0',
        select: null,
        pauseRotation: false,
        zoomTargetId: null,
        targetZoom: 1.0,
      );

      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SizedBox(
              width: 800,
              height: 480,
              child: renderBrainScene(
                scene,
                const NodeContext(view: 'local/apps/creator/view'),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.byType(InteractiveViewer), findsOneWidget);
      expect(find.text('Initial'), findsOneWidget);
      expect(find.text('Running'), findsOneWidget);
    },
  );
}
