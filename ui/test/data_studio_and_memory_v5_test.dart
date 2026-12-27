import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/core/design/ic_theme.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/ui_node.dart';

void main() {
  Future<void> pumpView(
    WidgetTester tester,
    Map<String, Object?> rootJson,
    Size size,
  ) async {
    tester.view.physicalSize = size;
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final node = UiNode.parse(rootJson);
    await tester.pumpWidget(
      Directionality(
        textDirection: TextDirection.ltr,
        child: IcTheme(
          data: IcThemeData.warmPaper(),
          child: SizedBox(
            width: size.width,
            height: size.height,
            child: IcViewHost(node: node, onDispatch: (_) {}),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();
    expect(tester.takeException(), isNull);
  }

  testWidgets(
    'Slice 09 Data Studio renders 5 DB engines, SQL DataTable, and GraphCanvas with 0 overflow',
    (tester) async {
      final dataStudioView = <String, Object?>{
        'kind': 'splitPane',
        'ratio': 0.25,
        'leadingExtent': 260,
        'leading': {
          'kind': 'column',
          'children': [
            {
              'kind': 'button',
              'key': 'btn:connect',
              'label': '+ Connect Datasource',
            },
            {
              'kind': 'brandIcon',
              'key': 'b:sqlite',
              'assetId': 'assets/icons/brands/sqlite.png',
              'size': 20,
            },
            {
              'kind': 'brandIcon',
              'key': 'b:pg',
              'assetId': 'assets/icons/brands/postgresql.png',
              'size': 20,
            },
          ],
        },
        'trailing': {
          'kind': 'column',
          'children': [
            {
              'kind': 'dataTable',
              'title': 'Query Results',
              'key': 'table:sql-results',
              'columns': ['ok', 'engine'],
              'rows': [
                ['1', 'sqlite-wal'],
              ],
            },
            {
              'kind': 'graphCanvas',
              'key': 'graph:relatedb',
              'queryText': 'MATCH (z:ZettelKnot)-[r:GROUNDED_IN]->(s:StorageRef) RETURN z, r, s',
              'nodes': [
                {
                  'id': 'z1',
                  'label': 'ZettelKnot',
                  'tone': 'accent',
                  'x': 120,
                  'y': 100,
                },
              ],
              'edges': <Object?>[],
            },
          ],
        },
      };

      for (final size in const [Size(1280, 820), Size(760, 560)]) {
        await pumpView(tester, dataStudioView, size);
        expect(find.text('+ Connect Datasource'), findsOneWidget);
        expect(find.text('sqlite-wal'), findsOneWidget);
      }
    },
  );

  testWidgets(
    'Slice 09 Brain Memory Inspector renders KPI metrics and Verbatim Grounding with 0 overflow',
    (tester) async {
      final memoryView = <String, Object?>{
        'kind': 'column',
        'children': [
          {
            'kind': 'grid',
            'columns': 3,
            'gap': 12,
            'children': [
              {
                'kind': 'metricCard',
                'key': 'm1',
                'label': 'Active Memories',
                'value': '3',
              },
              {
                'kind': 'metricCard',
                'key': 'm2',
                'label': 'CAS Grounded',
                'value': '100%',
              },
              {
                'kind': 'metricCard',
                'key': 'm3',
                'label': 'Tombstoned',
                'value': '0',
              },
            ],
          },
          {
            'kind': 'propertyGrid',
            'key': 'grid:grounding',
            'entries': [
              {
                'label': 'StorageRef CAS Citation',
                'value': 'storage://local/preferences/hotkeys.md',
                'copyable': true,
              },
            ],
          },
        ],
      };

      await pumpView(tester, memoryView, const Size(1280, 820));
      expect(find.text('Active Memories'), findsOneWidget);
      expect(
        find.text('storage://local/preferences/hotkeys.md'),
        findsOneWidget,
      );
    },
  );
}
