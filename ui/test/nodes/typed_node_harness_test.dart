import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import '../support/node_test_harness.dart';

void main() {
  testWidgets(
    'typed ButtonNode dispatches /act command without untyped JSON maps',
    (tester) async {
      final actions = await tester.pumpTypedNode(
        TestNodes.column([
          TestNodes.heading('Memory Rules', level: 1),
          TestNodes.button(
            'save-rule',
            'Save Rule',
            tone: 'accent',
            command: TestNodes.cmd('memory.save', args: {'scope': 'owner'}),
          ),
        ]),
      );

      await tester.tap(find.widgetWithText(UiMixButton, 'Save Rule'));
      await tester.pumpAndSettle();

      expect(actions.asJson, [
        {
          'kind': 'act',
          'neuron': 'local/apps/sample',
          'target': '.',
          'signal': 'memory.save',
          'args': {'scope': 'owner'},
        },
      ]);
    },
  );

  testWidgets(
    'typed HeaderBar Row + SpacerNode + FieldNode preserve layout physics and humanize paths',
    (tester) async {
      await tester.pumpTypedNode(
        TestNodes.column([
          TestNodes.row([
            TestNodes.heading('PhotoCraft', subtitle: 'Ready'),
            TestNodes.spacer(),
            TestNodes.button('mode-mcp', 'MCP', small: true),
          ]),
          TestNodes.button('clear-sel', 'Clear selection', small: true),
          TestNodes.field(
            'raw-path-field',
            name: 'owner/apps/files/folder_name',
            placeholder: 'Type name…',
          ),
        ]),
        brightness: Brightness.dark,
        surfaceSize: const Size(1100, 800),
      );

      expect(tester.takeException(), isNull);
      expect(tester.getSize(find.text('Clear selection')).width, lessThan(220));
      expect(
        tester.getTopLeft(find.text('MCP')).dx,
        greaterThan(tester.getTopLeft(find.text('PhotoCraft')).dx + 400),
      );
      expect(find.text('Folder name'), findsOneWidget);
    },
  );
}
