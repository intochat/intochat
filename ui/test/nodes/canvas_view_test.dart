import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/nodes/canvas_view.dart';

CanvasViewNode _sampleCanvasNode() => const CanvasViewNode(
  key: 'canvas',
  revision: 2,
  elements: [
    CanvasElement(
      id: 'api',
      shape: CanvasShape.rect,
      label: 'API Gateway',
      x: 40,
      y: 40,
      width: 160,
      height: 64,
      color: null,
    ),
    CanvasElement(
      id: 'db',
      shape: CanvasShape.ellipse,
      label: 'Postgres',
      x: 280,
      y: 40,
      width: 160,
      height: 64,
      color: null,
    ),
  ],
  edges: [
    CanvasEdge(
      id: 'e1',
      fromNodeId: 'api',
      toNodeId: 'db',
      label: 'SQL',
      directed: true,
    ),
  ],
  selectedElementId: null,
  error: null,
);

NodeContext _canvasContext() => NodeContext(
  view: 'local/apps/markdraw/view',
  generation: 1,
  actNeuron: 'local/apps/markdraw',
  childPath: 'canvas',
  childProps: const {
    'title': 'Architecture',
    'document': '/work/architecture.markdraw',
    'showGrid': true,
    'isEnabled': true,
  },
  send: (_) async => {'delivered': true},
);

void main() {
  testWidgets(
    'CanvasViewWidget fills bounded height instead of collapsing to a fixed height',
    (tester) async {
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.light),
          home: Scaffold(
            body: SizedBox(
              width: 780,
              height: 560,
              child: NodeRenderer.render(_sampleCanvasNode(), _canvasContext()),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(tester.takeException(), isNull);
      expect(tester.getSize(find.byType(MarkdrawCanvasViewWidget)).height, 560);
    },
  );

  testWidgets(
    'MarkdrawCanvasViewWidget falls back to 420px viewport height when parent height is unbounded',
    (tester) async {
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.light),
          home: Scaffold(
            body: SingleChildScrollView(
              child: SizedBox(
                width: 900,
                child: NodeRenderer.render(
                  _sampleCanvasNode(),
                  _canvasContext(),
                ),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(tester.takeException(), isNull);
      final totalHeight = tester
          .getSize(find.byType(MarkdrawCanvasViewWidget))
          .height;
      expect(totalHeight, greaterThanOrEqualTo(420));
    },
  );
}
