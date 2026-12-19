import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

NodeContext _ctx() => NodeContext(view: 'app/test', send: (_) async => null);

Widget _surface(Widget child, {double width = 1000, double height = 600}) {
  return MaterialApp(
    theme: UiTheme.light(null),
    home: Scaffold(
      body: SizedBox(width: width, height: height, child: child),
    ),
  );
}

void main() {
  testWidgets(
    'AppShellView omits empty shell-header-bar when toolbar is null while keeping sidebar toggle',
    (tester) async {
      final shell = Node.fromJson({
        'kind': 'appShell',
        'key': 'no-toolbar-shell',
        'sidebar': {'kind': 'text', 'text': 'Side'},
        'body': {'kind': 'text', 'text': 'Body'},
      });

      await tester.pumpWidget(_surface(NodeRenderer.render(shell, _ctx())));
      await tester.pumpAndSettle();

      expect(find.byKey(const ValueKey('shell-header-bar')), findsNothing);
      expect(
        find.byKey(const ValueKey('shell-toggle-sidebar')),
        findsOneWidget,
      );
      expect(find.byKey(const ValueKey('shell-sidebar-pane')), findsOneWidget);

      await tester.tap(find.byKey(const ValueKey('shell-toggle-sidebar')));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('shell-sidebar-pane')), findsNothing);
    },
  );

  testWidgets(
    'QueryTableViewNode virtualizes rows in bounded height and renders clean empty state',
    (tester) async {
      final table = Node.fromJson({
        'kind': 'queryTableView',
        'key': 'items-table',
        'loaded': true,
        'columnIds': ['name'],
        'rows': [
          for (var i = 0; i < 40; i++) ['Row $i'],
        ],
        'total': 40,
        'page': 1,
        'pageSize': 50,
      });

      expect(NodeRenderer.fills(table), isTrue);

      await tester.pumpWidget(_surface(NodeRenderer.render(table, _ctx())));
      await tester.pumpAndSettle();

      expect(find.byKey(const ValueKey('items-table/filter')), findsOneWidget);
      expect(find.byKey(const ValueKey('items-table/rows')), findsOneWidget);
      expect(tester.takeException(), isNull);

      // Empty state
      final emptyTable = Node.fromJson({
        'kind': 'queryTableView',
        'key': 'empty-table',
        'loaded': true,
        'columnIds': ['name'],
        'rows': const <Object?>[],
        'total': 0,
        'page': 1,
        'pageSize': 20,
      });

      await tester.pumpWidget(
        _surface(
          SingleChildScrollView(child: NodeRenderer.render(emptyTable, _ctx())),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('No rows'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'renderButton emits single Tooltip without duplicate Semantics button wrapper',
    (tester) async {
      final btn = Node.fromJson({
        'kind': 'button',
        'key': 'save-btn',
        'label': 'Save',
        'tooltip': 'Save changes',
      });

      await tester.pumpWidget(_surface(NodeRenderer.render(btn, _ctx())));
      await tester.pumpAndSettle();

      expect(find.byType(Tooltip), findsOneWidget);
      expect(find.byKey(const ValueKey('button:save-btn')), findsOneWidget);
    },
  );
}
