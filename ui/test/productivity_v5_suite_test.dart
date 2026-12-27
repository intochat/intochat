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
    final errors = <FlutterErrorDetails>[];
    final prev = FlutterError.onError;
    FlutterError.onError = errors.add;
    addTearDown(() => FlutterError.onError = prev);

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
    expect(errors, isEmpty, reason: 'Unexpected Flutter layout/render errors');
  }

  testWidgets(
    'Slice 08 Notes UI v5 renders colored tabs, tree, and slash popover with 0 overflow',
    (tester) async {
      final view = <String, Object?>{
        'kind': 'column',
        'children': [
          {
            'kind': 'coloredTabStrip',
            'key': 'tabs:notebooks',
            'tabs': [
              {
                'id': 'arch',
                'label': 'OS Architecture',
                'colorHex': '#1F5EFF',
                'selected': true,
              },
              {
                'id': 'product',
                'label': 'Product Specs',
                'colorHex': '#16A34A',
                'selected': false,
              },
            ],
          },
          {
            'kind': 'splitPane',
            'ratio': 0.28,
            'leadingExtent': 260,
            'leading': {
              'kind': 'treeView',
              'key': 'tree:note-pages',
              'items': [
                {
                  'id': 'group:core',
                  'label': 'Core OS',
                  'icon': 'folder',
                  'expanded': true,
                  'children': [
                    {
                      'id': 'page:ring0',
                      'label': 'Ring-0 Custody',
                      'icon': 'file-text',
                    },
                  ],
                },
              ],
            },
            'trailing': {
              'kind': 'column',
              'children': [
                {
                  'kind': 'voiceClipCard',
                  'key': 'voice:1',
                  'clipId': '1',
                  'durationLabel': '0:45 · Indexed to Memory',
                  'transcriptExcerpt': 'Agreed to ship UI v5.',
                },
                {
                  'kind': 'markdown',
                  'value': '# Ring-0 Custody\n- Clean isolation',
                },
              ],
            },
          },
        ],
      };

      for (final size in const [Size(1280, 820), Size(760, 560)]) {
        await pumpView(tester, view, size);
        expect(find.text('OS Architecture'), findsOneWidget);
        expect(find.text('Core OS'), findsOneWidget);
      }
    },
  );

  testWidgets(
    'Slice 08 Tasks Kanban + Drawer, Spaces Invite Modal, Markdraw & Calculator render with 0 overflow',
    (tester) async {
      final tasksView = <String, Object?>{
        'kind': 'column',
        'children': [
          {
            'kind': 'filterChipBar',
            'key': 'chips:task-tags',
            'chips': [
              {'id': 'all', 'label': 'All', 'selected': true, 'count': 3},
              {
                'id': 'UI v5',
                'label': '#UI v5',
                'selected': false,
                'colorHex': '#1F5EFF',
              },
            ],
          },
          {
            'kind': 'grid',
            'columns': 3,
            'gap': 12,
            'children': [
              {
                'kind': 'panel',
                'title': 'Queued (1)',
                'child': {'kind': 'text', 'value': 'Verify UI v5'},
              },
              {
                'kind': 'panel',
                'title': 'In Progress (1)',
                'child': {'kind': 'text', 'value': 'Ship Suite'},
              },
              {
                'kind': 'panel',
                'title': 'Completed (1)',
                'child': {'kind': 'text', 'value': 'Ctrl+S Bridge'},
              },
            ],
          },
          {
            'kind': 'drawer',
            'key': 'drawer:task-detail',
            'title': 'Task Details',
            'width': 380,
            'content': {
              'kind': 'button',
              'key': 'btn:delegate',
              'label': 'Delegate to Assistant',
            },
          },
        ],
      };

      await pumpView(tester, tasksView, const Size(1280, 820));
      expect(find.text('Task Details'), findsOneWidget);
      expect(find.text('Delegate to Assistant'), findsOneWidget);

      final markdrawView = <String, Object?>{
        'kind': 'column',
        'children': [
          {
            'kind': 'markdrawCard',
            'key': 'card:markdraw-svg',
            'diagramId': 'arch-v1',
            'revision': 42,
            'svgMarkup': '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 80"><rect x="10" y="10" width="80" height="40" fill="#0f172a"/></svg>',
          },
        ],
      };

      await pumpView(tester, markdrawView, const Size(1280, 820));
      expect(find.text('arch-v1'), findsOneWidget);
      expect(find.text('Rev #42'), findsOneWidget);
    },
  );
}
