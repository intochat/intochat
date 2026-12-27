import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

final class _FakeScreenRepo implements ScreenRepository {
  final List<UiCommand> dispatched = [];
  String profile = 'balanced';

  @override
  Future<PublishedScreenView> readScreen(String appId) async =>
      PublishedScreenView.fromPublishedJson({
        'generation': 1,
        'view': {
          'title': 'Settings',
          'root': {
            'kind': 'splitPane',
            'leading': {
              'kind': 'panel',
              'key': 'panel:nav',
              'children': [
                {
                  'kind': 'button',
                  'key': 'btn:nav-ai',
                  'label': 'AI & Routing',
                  'command': {'target': '.', 'signal': 'settings.select-pane'},
                },
              ],
            },
            'trailing': {
              'kind': 'neuronRef',
              'refKind': 'child',
              'neuronUri': 'ai',
            },
          },
        },
      });

  @override
  Future<PublishedScreenView> readChildScreen(
    String parentAppId,
    String childPath,
  ) async => PublishedScreenView.fromPublishedJson({
    'generation': 2,
    'view': {
      'title': 'AI & Routing',
      'root': {
        'kind': 'column',
        'children': [
          {'kind': 'heading', 'value': 'AI & Routing', 'level': 2},
          {'kind': 'text', 'value': 'Active profile: $profile'},
          {'kind': 'markdown', 'value': '**Smart routing** is `enabled`'},
          {
            'kind': 'codeBlock',
            'code': 'profile = "$profile"',
            'language': 'toml',
          },
          {'kind': 'divider', 'label': 'Controls'},
          {
            'kind': 'grid',
            'columns': 2,
            'children': [
              {
                'kind': 'toggle',
                'key': 'toggle:auto',
                'label': 'Auto route',
                'isOn': true,
                'onToggle': {'target': '.', 'signal': 'settings.ai.toggle'},
              },
              {
                'kind': 'checkBox',
                'key': 'chk:local',
                'label': 'Prefer local',
                'isOn': false,
                'onToggle': {'target': '.', 'signal': 'settings.ai.local'},
              },
            ],
          },
          {
            'kind': 'row',
            'children': [
              {'kind': 'badge', 'label': 'Local', 'tone': 'done'},
              {'kind': 'statusPill', 'statusKind': 'done', 'label': 'Healthy'},
              {
                'kind': 'iconButton',
                'key': 'ibtn:refresh',
                'icon': 'refresh-cw',
                'tooltip': 'Refresh',
                'command': {'target': '.', 'signal': 'settings.ai.refresh'},
              },
            ],
          },
          {
            'kind': 'textBox',
            'key': 'tb:key',
            'label': 'OpenRouter Key',
            'textBoxKind': 'secret',
            'onSubmit': {'target': '.', 'signal': 'settings.ai.key'},
          },
          {
            'kind': 'select',
            'key': 'sel:profile',
            'label': 'Priority',
            'selectedId': profile,
            'options': [
              {'id': 'balanced', 'label': 'Balanced'},
              {'id': 'local-first', 'label': 'Local First'},
            ],
            'onSelect': {'target': '.', 'signal': 'settings.ai.profile'},
          },
          {
            'kind': 'slider',
            'key': 'sld:temp',
            'label': 'Temperature',
            'value': 0.5,
            'min': 0,
            'max': 1,
            'step': 0.1,
            'onChange': {'target': '.', 'signal': 'settings.ai.temp'},
          },
          {
            'kind': 'tabs',
            'key': 'tabs:mode',
            'selectedId': 'a',
            'items': [
              {'id': 'a', 'label': 'Tab A'},
              {'id': 'b', 'label': 'Tab B'},
            ],
            'onSelect': {'target': '.', 'signal': 'settings.ai.tab'},
          },
          {
            'kind': 'dataTable',
            'title': 'Providers',
            'columns': ['Name', 'State'],
            'rows': [
              ['Ollama', 'Ready'],
            ],
          },
          {
            'kind': 'approvalCard',
            'key': 'appr:1',
            'id': '1',
            'title': 'Save key',
            'summary': 'Store credential',
            'status': 'pending',
            'rows': <Object?>[],
          },
          {'kind': 'emptyState', 'title': 'No warnings'},
        ],
      },
    },
  });

  @override
  Future<void> dispatch(String appId, UiCommand command) async {
    dispatched.add(command);
  }
}

void main() {
  testWidgets(
    'IcViewHost renders all 24 canonical nodes and routes child NeuronRef commands',
    (tester) async {
      final repo = _FakeScreenRepo();
      await tester.pumpWidget(
        IcRootApp(
          themeOverride: IcThemeData.warmPaper(),
          home: NeuronWindowScreen(appId: 'settings', repository: repo),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('AI & Routing'), findsWidgets);
      expect(find.text('Auto route'), findsOneWidget);
      expect(find.text('Ollama'), findsOneWidget);

      await tester.tap(find.text('Auto route'));
      await tester.pumpAndSettle();

      expect(repo.dispatched, isNotEmpty);
      expect(repo.dispatched.first.target, 'ai');
      expect(repo.dispatched.first.signal, 'settings.ai.toggle');
    },
  );
}
