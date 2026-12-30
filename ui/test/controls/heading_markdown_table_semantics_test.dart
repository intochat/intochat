import 'package:flutter/semantics.dart';
import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

Widget _appHarness(Widget child) =>
    IcRootApp(themeOverride: IcThemeData.warmPaper(), home: child);

List<SemanticsNode> _collectSemanticsNodes(
  WidgetTester tester, {
  bool Function(SemanticsNode node)? where,
}) {
  final results = <SemanticsNode>[];
  void visit(SemanticsNode node) {
    if (where == null || where(node)) {
      results.add(node);
    }
    node.visitChildren((child) {
      visit(child);
      return true;
    });
  }

  final root = tester.getSemantics(find.byType(IcRootApp));
  visit(root);
  return results;
}

SemanticsNode _findHeadingNode(WidgetTester tester, String labelContains) {
  final matches = _collectSemanticsNodes(
    tester,
    where: (n) {
      final data = n.getSemanticsData();
      return data.flagsCollection.isHeader &&
          data.label.contains(labelContains);
    },
  );
  expect(
    matches,
    hasLength(1),
    reason:
        'Expected exactly 1 heading SemanticsNode containing "$labelContains"',
  );
  return matches.single;
}

void main() {
  group('IcHeading primitive and HeadingUiNode', () {
    testWidgets('IcHeading exposes header: true and headingLevel 1 through 6', (
      tester,
    ) async {
      final semantics = tester.ensureSemantics();
      try {
        await tester.pumpWidget(
          _appHarness(
            Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                for (var lvl = 1; lvl <= 6; lvl++)
                  IcHeading(
                    text: 'Level $lvl Heading',
                    level: lvl,
                    subtitle: lvl == 1 ? 'Subtitle copy' : null,
                  ),
              ],
            ),
          ),
        );
        await tester.pump();

        for (var lvl = 1; lvl <= 6; lvl++) {
          final node = _findHeadingNode(tester, 'Level $lvl Heading');
          final data = node.getSemanticsData();
          expect(data.flagsCollection.isHeader, isTrue);
          expect(data.headingLevel, lvl);
        }
        expect(find.text('Subtitle copy'), findsOneWidget);
      } finally {
        semantics.dispose();
      }
    });

    testWidgets(
      'HeadingUiNode maps levels 1, 2, 3 to styles and headingLevel',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          final theme = IcThemeData.warmPaper();
          await tester.pumpWidget(
            _appHarness(
              Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  IcViewHost(
                    node: const HeadingUiNode(
                      value: 'Page Title',
                      level: 1,
                      subtitle: 'Overview',
                    ),
                    onDispatch: (_) {},
                  ),
                  IcViewHost(
                    node: const HeadingUiNode(value: 'Section Title', level: 2),
                    onDispatch: (_) {},
                  ),
                  IcViewHost(
                    node: const HeadingUiNode(
                      value: 'Subsection Title',
                      level: 3,
                    ),
                    onDispatch: (_) {},
                  ),
                ],
              ),
            ),
          );
          await tester.pump();

          expect(
            _findHeadingNode(
              tester,
              'Page Title',
            ).getSemanticsData().headingLevel,
            1,
          );
          expect(
            _findHeadingNode(
              tester,
              'Section Title',
            ).getSemanticsData().headingLevel,
            2,
          );
          expect(
            _findHeadingNode(
              tester,
              'Subsection Title',
            ).getSemanticsData().headingLevel,
            3,
          );

          expect(
            tester.widget<Text>(find.text('Page Title')).style,
            theme.type.h1,
          );
          expect(
            tester.widget<Text>(find.text('Section Title')).style,
            theme.type.h2,
          );
          expect(
            tester.widget<Text>(find.text('Subsection Title')).style,
            theme.type.h3,
          );
          expect(find.text('Overview'), findsOneWidget);
        } finally {
          semantics.dispose();
        }
      },
    );
  });

  group('Shared layout and feedback controls heading semantics', () {
    testWidgets(
      'IcPanel, IcHeaderBar, IcSettingSection, and IcEmptyState emit heading semantics',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          await tester.pumpWidget(
            _appHarness(
              const SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    IcHeaderBar(
                      title: 'Workspace Window',
                      subtitle: 'Connected',
                    ),
                    IcPanel(
                      title: 'System Overview',
                      subtitle: 'Healthy',
                      child: Text('Body'),
                    ),
                    IcSettingSection(
                      eyebrow: 'Security',
                      children: [
                        IcSettingRow(
                          title: 'Vault Lock',
                          control: Text('Enabled'),
                        ),
                      ],
                    ),
                    IcEmptyState(
                      title: 'No items yet',
                      body: 'Create your first item.',
                      framed: true,
                    ),
                    IcEmptyState(
                      title: 'Welcome Home',
                      body: 'Start a conversation.',
                      framed: false,
                    ),
                  ],
                ),
              ),
            ),
          );
          await tester.pump();

          expect(
            _findHeadingNode(
              tester,
              'Workspace Window',
            ).getSemanticsData().headingLevel,
            1,
          );
          expect(
            _findHeadingNode(
              tester,
              'System Overview',
            ).getSemanticsData().headingLevel,
            3,
          );
          expect(
            _findHeadingNode(
              tester,
              'SECURITY',
            ).getSemanticsData().headingLevel,
            3,
          );
          expect(
            _findHeadingNode(
              tester,
              'No items yet',
            ).getSemanticsData().headingLevel,
            3,
          );
          expect(
            _findHeadingNode(
              tester,
              'Welcome Home',
            ).getSemanticsData().headingLevel,
            1,
          );
        } finally {
          semantics.dispose();
        }
      },
    );

    testWidgets(
      'IcExpander emits heading, button, and expanded semantics and toggles on tap',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          await tester.pumpWidget(
            _appHarness(
              const Center(
                child: SizedBox(
                  width: 400,
                  child: IcExpander(
                    title: 'Advanced Options',
                    subtitle: 'Model parameters',
                    content: Text('Temperature: 0.7'),
                  ),
                ),
              ),
            ),
          );
          await tester.pump();

          var node = _findHeadingNode(tester, 'Advanced Options');
          var data = node.getSemanticsData();
          expect(data.flagsCollection.isHeader, isTrue);
          expect(data.headingLevel, 3);
          expect(data.flagsCollection.isButton, isTrue);
          expect(data.flagsCollection.isExpanded.toBoolOrNull(), isFalse);
          expect(find.text('Temperature: 0.7'), findsNothing);

          await tester.tap(find.text('Advanced Options'));
          await tester.pumpAndSettle();

          node = _findHeadingNode(tester, 'Advanced Options');
          data = node.getSemanticsData();
          expect(data.flagsCollection.isHeader, isTrue);
          expect(data.flagsCollection.isButton, isTrue);
          expect(data.flagsCollection.isExpanded.toBoolOrNull(), isTrue);
          expect(find.text('Temperature: 0.7'), findsOneWidget);
        } finally {
          semantics.dispose();
        }
      },
    );
  });

  group('IcMarkdown headings and bullet list semantics', () {
    testWidgets(
      'renders #, ##, ### as headings and groups consecutive bullets into list/listItem excluding bullet glyphs',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          final theme = IcThemeData.warmPaper();
          const md = '''
# Main Heading
## Sub Heading
### Detail Heading
- First bullet
* Second bullet
Paragraph break
- Second list item
```dart
final x = 1;
```
''';
          await tester.pumpWidget(
            _appHarness(
              const SingleChildScrollView(
                child: IcMarkdown(text: md, editorial: true),
              ),
            ),
          );
          await tester.pump();

          expect(
            _findHeadingNode(
              tester,
              'Main Heading',
            ).getSemanticsData().headingLevel,
            1,
          );
          expect(
            _findHeadingNode(
              tester,
              'Sub Heading',
            ).getSemanticsData().headingLevel,
            2,
          );
          expect(
            _findHeadingNode(
              tester,
              'Detail Heading',
            ).getSemanticsData().headingLevel,
            3,
          );
          // Preserves editorialTitle styling on editorial # headings.
          expect(
            tester.widget<Text>(find.text('Main Heading')).style,
            theme.type.editorialTitle,
          );

          final listNodes = _collectSemanticsNodes(
            tester,
            where: (n) => n.getSemanticsData().role == SemanticsRole.list,
          );
          expect(listNodes, hasLength(2));

          final firstListItems = <SemanticsNode>[];
          listNodes[0].visitChildren((child) {
            firstListItems.add(child);
            return true;
          });
          expect(firstListItems, hasLength(2));
          for (final item in firstListItems) {
            final data = item.getSemanticsData();
            expect(data.role, SemanticsRole.listItem);
            expect(data.label, isNot(contains('•')));
          }
          expect(firstListItems[0].getSemanticsData().label, 'First bullet');
          expect(firstListItems[1].getSemanticsData().label, 'Second bullet');

          final secondListItems = <SemanticsNode>[];
          listNodes[1].visitChildren((child) {
            secondListItems.add(child);
            return true;
          });
          expect(secondListItems, hasLength(1));
          expect(
            secondListItems[0].getSemanticsData().role,
            SemanticsRole.listItem,
          );
          expect(
            secondListItems[0].getSemanticsData().label,
            'Second list item',
          );
          expect(
            secondListItems[0].getSemanticsData().label,
            isNot(contains('•')),
          );
        } finally {
          semantics.dispose();
        }
      },
    );
  });

  group('IcDataTable semantics structure', () {
    testWidgets(
      'sortable and selectable table exposes table/row/columnHeader/cell roles, spoken sort states, paired cell headers, and row interaction without role errors',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          int? sortedCol;
          int? selectedRow;

          await tester.pumpWidget(
            _appHarness(
              Center(
                child: SizedBox(
                  width: 600,
                  child: IcDataTable(
                    title: 'Query Results',
                    columns: const ['Service', 'Latency', 'Status'],
                    rows: const [
                      ['Auth', '12ms', 'Healthy'],
                      ['Search', '45ms', 'Degraded'],
                    ],
                    sortColumn: 1,
                    sortAscending: false,
                    onSortColumn: (c) => sortedCol = c,
                    onSelectRow: (r) => selectedRow = r,
                  ),
                ),
              ),
            ),
          );
          await tester.pump();

          // Title is a heading outside SemanticsRole.table.
          final titleNode = _findHeadingNode(tester, 'Query Results');
          expect(titleNode.getSemanticsData().headingLevel, 3);
          expect(titleNode.parent?.role, isNot(SemanticsRole.table));

          // Table has 3 rows (1 header + 2 data rows).
          final tables = _collectSemanticsNodes(
            tester,
            where: (n) => n.getSemanticsData().role == SemanticsRole.table,
          );
          expect(tables, hasLength(1));

          final rows = <SemanticsNode>[];
          tables.single.visitChildren((child) {
            rows.add(child);
            return true;
          });
          expect(rows, hasLength(3));
          for (final row in rows) {
            expect(row.getSemanticsData().role, SemanticsRole.row);
          }

          // Header row has 3 columnHeader children with spoken sort state and no arrows.
          final headers = <SemanticsNode>[];
          rows[0].visitChildren((child) {
            headers.add(child);
            return true;
          });
          expect(headers, hasLength(3));
          for (final header in headers) {
            final data = header.getSemanticsData();
            expect(data.role, SemanticsRole.columnHeader);
            expect(data.flagsCollection.isHeader, isTrue);
            expect(data.label, isNot(contains('↑')));
            expect(data.label, isNot(contains('↓')));
            expect(data.label, isNot(contains('↕')));
          }
          expect(headers[0].getSemanticsData().label, 'Service, not sorted');
          expect(
            headers[1].getSemanticsData().label,
            'Latency, sorted descending',
          );
          expect(headers[2].getSemanticsData().label, 'Status, not sorted');

          // Data rows have 3 cell children each with paired column header labels.
          final row1Cells = <SemanticsNode>[];
          rows[1].visitChildren((child) {
            row1Cells.add(child);
            return true;
          });
          expect(row1Cells, hasLength(3));
          expect(row1Cells[0].getSemanticsData().role, SemanticsRole.cell);
          expect(row1Cells[0].getSemanticsData().label, 'Service: Auth');
          expect(row1Cells[1].getSemanticsData().label, 'Latency: 12ms');
          expect(row1Cells[2].getSemanticsData().label, 'Status: Healthy');

          // Sorting tap works.
          await tester.tap(find.text('Service'));
          await tester.pump();
          expect(sortedCol, 0);

          // Row tap works.
          await tester.tap(find.text('Search'));
          await tester.pump();
          expect(selectedRow, 1);

          // Keyboard activation on selectable row works.
          selectedRow = null;
          // Move focus across the 3 sortable header buttons to the first data row.
          for (var i = 0; i < 4; i++) {
            await tester.sendKeyEvent(LogicalKeyboardKey.tab);
            await tester.pump();
          }
          await tester.sendKeyEvent(LogicalKeyboardKey.enter);
          await tester.pump();
          expect(selectedRow, 0);
        } finally {
          semantics.dispose();
        }
      },
    );

    testWidgets(
      'non-sortable and empty IcDataTable keeps No rows outside SemanticsRole.table and exposes ascending sort state',
      (tester) async {
        final semantics = tester.ensureSemantics();
        try {
          await tester.pumpWidget(
            _appHarness(
              const Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  SizedBox(
                    width: 480,
                    child: IcDataTable(
                      title: 'Empty Table',
                      columns: ['Name', 'Value'],
                      rows: [],
                    ),
                  ),
                  SizedBox(
                    width: 480,
                    child: IcDataTable(
                      title: 'Ascending Table',
                      columns: ['Name'],
                      rows: [
                        ['Alpha'],
                      ],
                      sortColumn: 0,
                      sortAscending: true,
                      onSortColumn: _noopSort,
                    ),
                  ),
                ],
              ),
            ),
          );
          await tester.pump();

          final noRowsNode = _collectSemanticsNodes(
            tester,
            where: (n) => n.getSemanticsData().label == 'No rows',
          );
          expect(noRowsNode, hasLength(1));
          expect(noRowsNode.single.parent?.role, isNot(SemanticsRole.table));

          final ascendingHeaders = _collectSemanticsNodes(
            tester,
            where: (n) =>
                n.getSemanticsData().role == SemanticsRole.columnHeader &&
                n.getSemanticsData().label == 'Name, sorted ascending',
          );
          expect(ascendingHeaders, hasLength(1));
        } finally {
          semantics.dispose();
        }
      },
    );
  });
}

void _noopSort(int _) {}
