import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/host/console/command_palette.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  testWidgets(
    'Inline SelectNode, ToggleNode, and CheckBoxNode render and dispatch signals',
    (tester) async {
      final actions = <UiAction>[];
      final ctx = NodeContext(
        view: 'b_test/apps/settings/view',
        send: (a) async {
          actions.add(a);
          return null;
        },
      );

      final col = Node.fromJson({
        'kind': 'column',
        'children': [
          {
            'kind': 'select',
            'key': 'general:theme-mode',
            'label': 'Appearance mode',
            'selectedId': 'auto',
            'options': [
              {'id': 'auto', 'label': 'Auto'},
              {'id': 'dark', 'label': 'Dark'},
            ],
            'onSelect': {
              'target': '.',
              'signal': 'settings.select',
              'args': {'key': 'general:theme-mode', 'id': ''},
            },
          },
          {
            'kind': 'toggle',
            'key': 'general:compact',
            'label': 'Compact mode',
            'isOn': false,
            'onToggle': {
              'target': '.',
              'signal': 'settings.set-toggle',
              'args': {'key': 'general:compact', 'isOn': false},
            },
          },
          {
            'kind': 'checkBox',
            'key': 'general:tips',
            'label': 'Show tips',
            'isOn': true,
            'onToggle': {
              'target': '.',
              'signal': 'settings.set-toggle',
              'args': {'key': 'general:tips', 'isOn': true},
            },
          },
        ],
      });

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.light(null),
          home: Scaffold(body: NodeRenderer.render(col, ctx)),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('This component cannot be displayed.'), findsNothing);
      expect(find.text('Auto'), findsOneWidget);
      expect(find.text('Compact mode'), findsOneWidget);
      expect(find.text('Show tips'), findsOneWidget);

      await tester.tap(find.text('Compact mode'));
      await tester.pumpAndSettle();
      expect(actions, isNotEmpty);
      final act = actions.last as ActAction;
      expect(act.signal, 'settings.set-toggle');
      expect((act.args as Map)['isOn'], isTrue);
    },
  );

  testWidgets(
    'CommandPalette supports inline math (=), quick commands (>), and Ask Ino',
    (tester) async {
      String? asked;
      var toggledCompanion = false;
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.dark(null),
          home: Scaffold(
            body: CommandPalette(
              onClose: () {},
              onAskIno: (q) => asked = q,
              onToggleCompanion: () => toggledCompanion = true,
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.enterText(find.byType(EditableText).first, '= (12 + 8) * 3');
      await tester.pumpAndSettle();
      expect(find.textContaining('60'), findsAtLeastNWidgets(1));

      await tester.enterText(find.byType(EditableText).first, '> companion');
      await tester.pumpAndSettle();
      await tester.tap(find.textContaining('Companion').first);
      await tester.pumpAndSettle();
      expect(toggledCompanion, isTrue);

      await tester.enterText(
        find.byType(EditableText).first,
        'summarize architecture',
      );
      await tester.pumpAndSettle();
      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pumpAndSettle();
      expect(asked, 'summarize architecture');
    },
  );
}
