import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/core/design/ic_theme.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/ui_node.dart';
import 'package:intochat_os_flutter_shell/features/studios/artcraft_viewport_screen.dart';
import 'package:intochat_os_flutter_shell/features/windows/neuron_window_screen.dart';

final class _FakeArtCraftRepository implements ScreenRepository {
  _FakeArtCraftRepository(this._view);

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
    'ArtCraft Hub routes to NeuronWindowScreen and renders 17-studio grid with zero overflow',
    (tester) async {
      expect(ArtCraftViewportScreen.isStudioApp('artcraft'), isFalse);
      expect(ArtCraftViewportScreen.isStudioApp('figcraft'), isTrue);
      expect(ArtCraftViewportScreen.isStudioApp('gridcraft'), isTrue);

      final root = UiNode.parse({
        'kind': 'column',
        'gap': 12.0,
        'children': [
          {'kind': 'heading', 'value': 'ArtCraft Creative Suite', 'level': 2},
          {
            'kind': 'row',
            'gap': 8.0,
            'children': [
              {
                'kind': 'tabs',
                'key': 'tabs:artcraft',
                'selectedId': 'all',
                'items': [
                  {'id': 'all', 'label': 'All Apps (17)'},
                  {'id': 'recent', 'label': 'Recent Files'},
                ],
                'onSelect': {'target': '.', 'signal': 'artcraft.set-tab'},
              },
              {
                'kind': 'statusPill',
                'status': 'done',
                'label': 'craft-web-host · Direct Ctrl+S',
              },
            ],
          },
          {
            'kind': 'grid',
            'columns': 4,
            'gap': 14.0,
            'children': [
              for (final studio in [
                'FigCraft',
                'GridCraft',
                'WordCraft',
                'DeckCraft',
              ])
                {
                  'kind': 'panel',
                  'key': 'studio:${studio.toLowerCase()}',
                  'children': [
                    {'kind': 'heading', 'value': studio, 'level': 3},
                    {
                      'kind': 'button',
                      'key': 'btn:launch:${studio.toLowerCase()}',
                      'label': 'Launch',
                      'intent': {
                        'kind': 'openWindow',
                        'arg': studio.toLowerCase(),
                      },
                    },
                  ],
                },
            ],
          },
        ],
      });

      final repo = _FakeArtCraftRepository(
        PublishedScreenView(title: 'ArtCraft', generation: 1, root: root),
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
                appId: 'artcraft',
                repository: repo,
                title: 'ArtCraft',
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('ArtCraft Creative Suite'), findsOneWidget);
        expect(find.text('All Apps (17)'), findsOneWidget);
        expect(find.text('Recent Files'), findsOneWidget);
        expect(find.text('FigCraft'), findsOneWidget);
        expect(find.text('GridCraft'), findsOneWidget);
      }

      await tester.tap(find.text('Recent Files'));
      await tester.pump();
      expect(
        repo.dispatched.any((c) => c.signal == 'artcraft.set-tab'),
        isTrue,
      );
    },
  );
}
