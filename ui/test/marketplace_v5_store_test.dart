import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/core/design/ic_theme.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/core/neuron_ui/ui_node.dart';
import 'package:intochat_os_flutter_shell/features/windows/neuron_window_screen.dart';

final class _FakeMarketplaceRepository implements ScreenRepository {
  _FakeMarketplaceRepository(this._view);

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
    'Marketplace 4-tab App Store and Permission Consent modal render with zero overflow',
    (tester) async {
      final root = UiNode.parse({
        'kind': 'column',
        'gap': 16.0,
        'children': [
          {
            'kind': 'row',
            'gap': 8.0,
            'children': [
              {
                'kind': 'textBox',
                'key': 'textbox:search',
                'label': 'Search',
                'value': '',
                'placeholder': 'Search apps, ArtCraft studios & connectors...',
              },
              {
                'kind': 'tabs',
                'key': 'tabs:store',
                'selectedId': 'discover',
                'items': [
                  {'id': 'discover', 'label': 'Discover'},
                  {'id': 'apps', 'label': 'Apps & Studios'},
                  {'id': 'connectors', 'label': 'Connectors'},
                  {'id': 'installed', 'label': 'Installed'},
                ],
                'onSelect': {'target': '.', 'signal': 'marketplace.set-tab'},
              },
              {
                'kind': 'button',
                'key': 'btn:install-link',
                'label': 'Install by Link',
                'icon': 'link-2',
                'command': {
                  'target': '.',
                  'signal': 'marketplace.open-link-modal',
                },
              },
            ],
          },
          {
            'kind': 'grid',
            'columns': 3,
            'gap': 16.0,
            'children': [
              for (final title in [
                'GridCraft',
                'FigCraft',
                'GitHub',
                'Linear',
                'Google Drive',
                'Vaultwarden',
              ])
                {
                  'kind': 'panel',
                  'key': 'card:${title.toLowerCase()}',
                  'children': [
                    {'kind': 'heading', 'value': title, 'level': 3},
                    {
                      'kind': 'text',
                      'value': 'Verified IntoChat package.',
                      'tone': 'muted',
                    },
                  ],
                },
            ],
          },
          {
            'kind': 'modalOverlay',
            'key': 'modal:install-consent',
            'title': 'Install GitHub Connector?',
            'width': 540.0,
            'onClose': {'target': '.', 'signal': 'marketplace.cancel-consent'},
            'content': {
              'kind': 'column',
              'gap': 12.0,
              'children': [
                {
                  'kind': 'panel',
                  'key': 'perm:github:0',
                  'children': [
                    {
                      'kind': 'text',
                      'value': 'Read issues, PRs & repositories',
                    },
                  ],
                },
                {
                  'kind': 'panel',
                  'key': 'perm:github:1',
                  'children': [
                    {
                      'kind': 'text',
                      'value': 'Store OAuth token in PIN-Vault (never visible to chat messages)',
                    },
                  ],
                },
                {
                  'kind': 'row',
                  'gap': 8.0,
                  'children': [
                    {
                      'kind': 'button',
                      'key': 'btn:cancel-consent',
                      'label': 'Cancel',
                      'command': {
                        'target': '.',
                        'signal': 'marketplace.cancel-consent',
                      },
                    },
                    {
                      'kind': 'button',
                      'key': 'btn:confirm-install',
                      'label': 'Install & Allow',
                      'tone': 'accent',
                      'command': {
                        'target': '.',
                        'signal': 'marketplace.confirm-install',
                        'args': {'id': 'github'},
                      },
                    },
                  ],
                },
              ],
            },
          },
        ],
      });

      final repo = _FakeMarketplaceRepository(
        PublishedScreenView(title: 'Marketplace', generation: 1, root: root),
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
                appId: 'marketplace',
                repository: repo,
                title: 'Marketplace',
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Discover'), findsOneWidget);
        expect(find.text('Apps & Studios'), findsOneWidget);
        expect(find.text('Connectors'), findsOneWidget);
        expect(find.text('Installed'), findsOneWidget);
        expect(find.text('Install GitHub Connector?'), findsOneWidget);
        expect(find.text('Install & Allow'), findsOneWidget);
      }

      await tester.tap(find.text('Install & Allow'));
      await tester.pump();
      expect(
        repo.dispatched.any((c) => c.signal == 'marketplace.confirm-install'),
        isTrue,
      );
    },
  );
}
