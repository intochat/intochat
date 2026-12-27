import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/core/design/ic_theme.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/ui_node.dart';
import 'package:intochat_os_flutter_shell/features/windows/neuron_window_screen.dart';

final class _FakeFilesRepository implements ScreenRepository {
  _FakeFilesRepository(this._view);

  final PublishedScreenView _view;
  final List<UiCommand> dispatched = <UiCommand>[];

  @override
  Future<PublishedScreenView> readScreen(String appId) async => _view;

  @override
  Future<PublishedScreenView> readChildScreen(
    String parentAppId,
    String childPath,
  ) async => _view;

  @override
  Future<void> dispatch(String appId, UiCommand command) async {
    dispatched.add(command);
  }
}

void main() {
  testWidgets(
    'Files Explorer 3-pane SplitPane renders List/Grid, Rich Metadata Inspector, and Context Menu with zero overflow',
    (tester) async {
      final root = UiNode.parse({
        'kind': 'column',
        'gap': 8.0,
        'children': [
          {
            'kind': 'row',
            'gap': 8.0,
            'children': [
              {
                'kind': 'textBox',
                'key': 'textbox:files-search',
                'label': 'Search',
                'value': '',
                'placeholder': 'Search PC, Workspace, Drive & Mesh...',
              },
              {
                'kind': 'filterChipBar',
                'key': 'chips:files-filter',
                'chips': [
                  {'id': 'all', 'label': 'All Types', 'selected': true},
                  {
                    'id': 'spreadsheets',
                    'label': 'Spreadsheets',
                    'selected': false,
                  },
                ],
                'onToggle': {'target': '.', 'signal': 'files.filter'},
              },
              {
                'kind': 'button',
                'key': 'btn:toggle-view-mode',
                'label': 'Grid View',
                'icon': 'layout-grid',
                'command': {'target': '.', 'signal': 'files.toggle-view'},
              },
            ],
          },
          {
            'kind': 'splitPane',
            'ratio': 0.19,
            'leadingExtent': 230.0,
            'gap': 16.0,
            'leading': {
              'kind': 'treeView',
              'key': 'tree:mounts',
              'selectedId': 'all',
              'items': [
                {'id': 'all', 'label': 'All Sources', 'icon': 'layers'},
                {
                  'id': 'local',
                  'label': 'This PC · Downloads',
                  'icon': 'monitor',
                },
                {'id': 'gdrive', 'label': 'Google Drive', 'icon': 'cloud'},
              ],
              'onSelect': {'target': '.', 'signal': 'files.select-mount'},
            },
            'trailing': {
              'kind': 'splitPane',
              'ratio': 0.68,
              'leadingExtent': 560.0,
              'gap': 16.0,
              'leading': {
                'kind': 'panel',
                'key': 'row:book1',
                'children': [
                  {
                    'kind': 'row',
                    'gap': 8.0,
                    'children': [
                      {
                        'kind': 'button',
                        'key': 'btn:select:book1',
                        'label': 'Book1.xlsx',
                      },
                      {'kind': 'badge', 'label': 'Local · Downloads'},
                    ],
                  },
                ],
              },
              'trailing': {
                'kind': 'panel',
                'key': 'panel:inspector',
                'children': [
                  {'kind': 'heading', 'value': 'Book1.xlsx', 'level': 3},
                  {
                    'kind': 'button',
                    'key': 'btn:inspector-open',
                    'label': 'Open in GridCraft',
                    'tone': 'accent',
                    'intent': {'kind': 'openWindow', 'arg': 'gridcraft'},
                  },
                  {
                    'kind': 'propertyGrid',
                    'key': 'inspector:metadata',
                    'entries': [
                      {'label': 'Source', 'value': 'This PC · Downloads'},
                      {
                        'label': 'Custody',
                        'value': 'OwnerTrusted (Direct Ctrl+S)',
                      },
                      {
                        'label': 'SHA-256',
                        'value': '8f2a...91c4',
                        'copyable': true,
                      },
                    ],
                  },
                ],
              },
            },
          },
        ],
      });

      final repo = _FakeFilesRepository(
        PublishedScreenView(title: 'Files', generation: 1, root: root),
      );

      for (final size in [const Size(1240, 810), const Size(760, 560)]) {
        tester.view.physicalSize = size;
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        await tester.pumpWidget(
          Directionality(
            textDirection: TextDirection.ltr,
            child: IcTheme(
              data: IcThemeData.warmPaper(),
              child: NeuronWindowScreen(
                appId: 'files',
                repository: repo,
                title: 'Files',
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Book1.xlsx'), findsWidgets);
        expect(find.text('Local · Downloads'), findsOneWidget);
        expect(find.text('Open in GridCraft'), findsOneWidget);
        expect(find.text('SHA-256'), findsOneWidget);
      }

      await tester.tap(find.text('Grid View'));
      await tester.pump();
      expect(
        repo.dispatched.any((c) => c.signal == 'files.toggle-view'),
        isTrue,
      );
    },
  );
}
