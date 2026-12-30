import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/features/studios/artcraft_viewport_screen.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

import '../helpers/fake_screen_repository.dart';

void main() {
  group('ArtCraftViewportScreen studio ID helpers', () {
    test(
      'normalizeStudioId trims, lowercases, strips query and artcraft. prefix',
      () {
        expect(
          ArtCraftViewportScreen.normalizeStudioId('FigCraft'),
          'figcraft',
        );
        expect(
          ArtCraftViewportScreen.normalizeStudioId(
            '  artcraft.GridCraft?doc=a.xlsx ',
          ),
          'gridcraft',
        );
        expect(
          ArtCraftViewportScreen.normalizeStudioId('artcraft.sculta'),
          'sculta',
        );
      },
    );

    test('isStudioApp returns true for all 17 known studios and false for shell apps', () {
      for (final studio in ArtCraftViewportScreen.knownStudios) {
        expect(
          ArtCraftViewportScreen.isStudioApp(studio),
          isTrue,
          reason: 'Expected $studio to be recognized as a studio app',
        );
        expect(
          ArtCraftViewportScreen.isStudioApp('artcraft.$studio?mode=edit'),
          isTrue,
          reason: 'Expected prefixed/query $studio to be recognized',
        );
      }

      for (final nonStudio in const [
        'artcraft',
        'settings',
        'ino',
        'files',
        'marketplace',
        '',
      ]) {
        expect(
          ArtCraftViewportScreen.isStudioApp(nonStudio),
          isFalse,
          reason: 'Expected $nonStudio not to be treated as a studio app',
        );
      }
    });
  });

  group('NeuronWindowScreen routing and lifecycle', () {
    testWidgets(
      'settings app with initialPane normalizes appId and dispatches settings.select-pane',
      (tester) async {
        final repo = FakeScreenRepository(
          view: const PublishedScreenView(
            title: 'Settings',
            generation: 1,
            root: HeadingUiNode(value: 'Settings Root', level: 2),
          ),
        );
        addTearDown(repo.close);

        await tester.pumpWidget(
          IcRootApp(
            themeOverride: IcThemeData.warmPaper(),
            home: NeuronWindowScreen(
              appId: 'app.Settings',
              initialPane: ' Vault ',
              repository: repo,
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Settings Root'), findsOneWidget);
        expect(repo.readScreenCalls.first, 'settings');
        expect(repo.dispatchedCalls, hasLength(1));
        expect(repo.dispatchedCalls.single.appId, 'settings');
        expect(repo.dispatchedCalls.single.command.target, '.');
        expect(
          repo.dispatchedCalls.single.command.signal,
          'settings.select-pane',
        );
        expect(repo.dispatchedCalls.single.command.args, {'pane': 'vault'});
      },
    );

    testWidgets(
      'non-settings app ignores initialPane and does not dispatch settings.select-pane',
      (tester) async {
        final repo = FakeScreenRepository(
          view: const PublishedScreenView(
            title: 'Files',
            generation: 1,
            root: HeadingUiNode(value: 'Files Root', level: 2),
          ),
        );
        addTearDown(repo.close);

        await tester.pumpWidget(
          IcRootApp(
            themeOverride: IcThemeData.warmPaper(),
            home: NeuronWindowScreen(
              appId: 'files',
              initialPane: 'vault',
              repository: repo,
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Files Root'), findsOneWidget);
        expect(repo.readScreenCalls, ['files']);
        expect(repo.dispatched, isEmpty);
      },
    );

    testWidgets(
      'studio appId routes directly to ArtCraftViewportScreen without calling readScreen',
      (tester) async {
        final repo = FakeScreenRepository(
          view: const PublishedScreenView(
            title: 'Unused',
            generation: 1,
            root: TextUiNode(value: 'Should not load'),
          ),
        );
        addTearDown(repo.close);

        await tester.pumpWidget(
          IcRootApp(
            themeOverride: IcThemeData.warmPaper(),
            home: NeuronWindowScreen(appId: 'app.figcraft', repository: repo),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.byType(ArtCraftViewportScreen), findsOneWidget);
        final studioWidget = tester.widget<ArtCraftViewportScreen>(
          find.byType(ArtCraftViewportScreen),
        );
        expect(studioWidget.studioId, 'figcraft');
        expect(repo.readScreenCalls, isEmpty);
      },
    );

    testWidgets(
      'renders error state with Try again button on read failure and recovers on retry',
      (tester) async {
        final repo = FakeScreenRepository(
          view: const PublishedScreenView(
            title: 'Notes',
            generation: 1,
            root: HeadingUiNode(value: 'Recovered Notes', level: 2),
          ),
          readError: StateError('connection refused'),
        );
        addTearDown(repo.close);

        await tester.pumpWidget(
          IcRootApp(
            themeOverride: IcThemeData.warmPaper(),
            home: NeuronWindowScreen(appId: 'notes', repository: repo),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Could not load notes'), findsOneWidget);
        expect(find.text('Try again'), findsOneWidget);

        repo.readError = null;
        await tester.tap(find.text('Try again'));
        await tester.pumpAndSettle();

        expect(find.text('Recovered Notes'), findsOneWidget);
        expect(find.text('Could not load notes'), findsNothing);
      },
    );

    testWidgets(
      'toggles web header chrome via showHeader and invokes onClose callback',
      (tester) async {
        var closed = false;
        final repo = FakeScreenRepository(
          view: const PublishedScreenView(
            title: 'Marketplace',
            generation: 1,
            root: TextUiNode(value: 'Catalog'),
          ),
        );
        addTearDown(repo.close);

        await tester.pumpWidget(
          IcRootApp(
            themeOverride: IcThemeData.warmPaper(),
            home: NeuronWindowScreen(
              appId: 'marketplace',
              title: 'Marketplace',
              repository: repo,
              showHeader: true,
              onClose: () => closed = true,
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Marketplace'), findsOneWidget);
        expect(find.bySemanticsLabel('Refresh'), findsOneWidget);
        expect(find.bySemanticsLabel('Close'), findsOneWidget);

        await tester.tap(find.bySemanticsLabel('Close'));
        await tester.pump();
        expect(closed, isTrue);
      },
    );
  });
}
