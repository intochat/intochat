import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

import '../helpers/fake_screen_repository.dart';

void main() {
  Future<void> pumpHost(
    WidgetTester tester, {
    required Map<String, Object?> rootJson,
    required void Function(UiCommand) onDispatch,
    UiIntentHandler? onIntent,
    String? parentAppId,
    ScreenRepository? repository,
    int refreshEpoch = 0,
    Size viewport = const Size(1024, 768),
  }) async {
    tester.view.physicalSize = viewport;
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    await tester.pumpWidget(
      IcRootApp(
        themeOverride: IcThemeData.warmPaper(),
        home: SizedBox(
          width: viewport.width,
          height: viewport.height,
          child: IcViewHost(
            node: UiNode.parse(rootJson),
            onDispatch: onDispatch,
            onIntent: onIntent,
            parentAppId: parentAppId,
            repository: repository,
            refreshEpoch: refreshEpoch,
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();
  }

  group('IcViewHost behavior', () {
    testWidgets(
      'dispatches exact UiCommand signals and payloads for interactive controls including toast and approvalCard',
      (tester) async {
        final dispatched = <UiCommand>[];

        await pumpHost(
          tester,
          onDispatch: dispatched.add,
          rootJson: {
            'kind': 'scrollViewer',
            'key': 'sv:dispatch',
            'padding': 16,
            'child': {
              'kind': 'column',
              'gap': 12,
              'children': [
                {
                  'kind': 'button',
                  'key': 'btn:confirm',
                  'label': 'Confirm Install',
                  'command': {
                    'target': '.',
                    'signal': 'marketplace.confirm-install',
                    'args': {'id': 'github'},
                  },
                },
                {
                  'kind': 'tabs',
                  'key': 'tabs:view',
                  'selectedId': 'all',
                  'items': [
                    {'id': 'all', 'label': 'All'},
                    {'id': 'recent', 'label': 'Recent'},
                  ],
                  'onSelect': {'target': '.', 'signal': 'artcraft.set-tab'},
                },
                {
                  'kind': 'toggleButton',
                  'key': 'tb:bold',
                  'label': 'Bold',
                  'isPressed': false,
                  'onToggle': {'target': '.', 'signal': 'editor.bold'},
                },
                {
                  'kind': 'buttonGroup',
                  'key': 'bg:range',
                  'selectedId': 'day',
                  'items': [
                    {'id': 'day', 'label': 'Day'},
                    {'id': 'week', 'label': 'Week'},
                  ],
                  'onSelect': {'target': '.', 'signal': 'calendar.range'},
                },
                {
                  'kind': 'toast',
                  'key': 'toast:saved',
                  'message': 'Saved draft',
                  'actionLabel': 'Undo',
                  'onAction': {'target': '.', 'signal': 'toast.undo'},
                },
                {
                  'kind': 'approvalCard',
                  'key': 'ap:1',
                  'id': 'ap1',
                  'title': 'Approve change',
                  'summary': 'Pending review',
                  'status': 'pending',
                  'approveLabel': 'Allow once',
                  'rejectLabel': 'Deny',
                  'onApprove': {
                    'target': '.',
                    'signal': 'ap.ok',
                    'args': {'id': 'ap1'},
                  },
                  'onReject': {
                    'target': '.',
                    'signal': 'ap.no',
                    'args': {'id': 'ap1'},
                  },
                  'rows': [
                    {'label': 'Theme', 'oldValue': 'Light', 'newValue': 'Dark'},
                  ],
                },
              ],
            },
          },
        );

        await tester.tap(find.text('Confirm Install'));
        await tester.pump();
        expect(dispatched.last.target, '.');
        expect(dispatched.last.signal, 'marketplace.confirm-install');
        expect(dispatched.last.args, {'id': 'github'});

        await tester.tap(find.text('Recent'));
        await tester.pump();
        expect(dispatched.last.signal, 'artcraft.set-tab');
        expect(dispatched.last.value, 'recent');

        await tester.tap(find.text('Bold'));
        await tester.pump();
        expect(dispatched.last.signal, 'editor.bold');

        await tester.tap(find.text('Week'));
        await tester.pump();
        expect(dispatched.last.signal, 'calendar.range');
        expect(dispatched.last.value, 'week');

        await tester.tap(find.text('Undo'));
        await tester.pump();
        expect(dispatched.last.target, '.');
        expect(dispatched.last.signal, 'toast.undo');

        await tester.ensureVisible(find.text('Allow once'));
        await tester.pumpAndSettle();
        await tester.tap(find.text('Allow once'));
        await tester.pump();
        expect(dispatched.last.signal, 'ap.ok');
        expect(dispatched.last.args, {'id': 'ap1'});

        await tester.tap(find.text('Deny'));
        await tester.pump();
        expect(dispatched.last.signal, 'ap.no');
        expect(dispatched.last.args, {'id': 'ap1'});
      },
    );

    testWidgets(
      'invokes onIntent when node has intent without command, and prefers command when both exist',
      (tester) async {
        final dispatched = <UiCommand>[];
        final intents = <UiIntent>[];

        await pumpHost(
          tester,
          onDispatch: dispatched.add,
          onIntent: intents.add,
          rootJson: {
            'kind': 'column',
            'gap': 12,
            'children': [
              {
                'kind': 'button',
                'key': 'btn:open-gridcraft',
                'label': 'Open in GridCraft',
                'intent': {'kind': 'openWindow', 'arg': 'gridcraft'},
              },
              {
                'kind': 'listItem',
                'key': 'li:open-notes',
                'title': 'Launch Notes',
                'intent': {'kind': 'openWindow', 'arg': 'notes'},
              },
              {
                'kind': 'button',
                'key': 'btn:cmd-wins',
                'label': 'Command Precedence',
                'command': {'target': '.', 'signal': 'explicit.cmd'},
                'intent': {'kind': 'openWindow', 'arg': 'ignored'},
              },
            ],
          },
        );

        await tester.tap(find.text('Open in GridCraft'));
        await tester.pump();
        expect(dispatched, isEmpty);
        expect(intents, hasLength(1));
        expect(intents.last.kind, 'openWindow');
        expect(intents.last.arg, 'gridcraft');

        await tester.tap(find.text('Launch Notes'));
        await tester.pump();
        expect(intents, hasLength(2));
        expect(intents.last.kind, 'openWindow');
        expect(intents.last.arg, 'notes');

        await tester.tap(find.text('Command Precedence'));
        await tester.pump();
        expect(dispatched, hasLength(1));
        expect(dispatched.single.signal, 'explicit.cmd');
        expect(intents, hasLength(2));
      },
    );

    testWidgets(
      'suppresses nodes with visible: false while rendering visible siblings',
      (tester) async {
        await pumpHost(
          tester,
          onDispatch: (_) {},
          rootJson: {
            'kind': 'column',
            'gap': 8,
            'children': [
              {
                'kind': 'button',
                'key': 'btn:visible',
                'label': 'Visible Action',
                'visible': true,
              },
              {
                'kind': 'button',
                'key': 'btn:hidden',
                'label': 'Hidden Button',
                'visible': false,
              },
              {
                'kind': 'textBox',
                'key': 'tb:hidden',
                'label': 'Hidden Input',
                'visible': false,
              },
              {
                'kind': 'toggle',
                'key': 'tgl:hidden',
                'label': 'Hidden Toggle',
                'isOn': true,
                'visible': false,
              },
              {
                'kind': 'checkBox',
                'key': 'chk:hidden',
                'label': 'Hidden CheckBox',
                'isOn': false,
                'visible': false,
              },
              {
                'kind': 'select',
                'key': 'sel:hidden',
                'label': 'Hidden Select',
                'selectedId': 'a',
                'options': [
                  {'id': 'a', 'label': 'Option A'},
                ],
                'visible': false,
              },
              {
                'kind': 'slider',
                'key': 'sld:hidden',
                'label': 'Hidden Slider',
                'value': 0.5,
                'min': 0,
                'max': 1,
                'visible': false,
              },
            ],
          },
        );

        expect(find.text('Visible Action'), findsOneWidget);
        expect(find.text('Hidden Button'), findsNothing);
        expect(find.text('Hidden Input'), findsNothing);
        expect(find.text('Hidden Toggle'), findsNothing);
        expect(find.text('Hidden CheckBox'), findsNothing);
        expect(find.text('Hidden Select'), findsNothing);
        expect(find.text('Hidden Slider'), findsNothing);
      },
    );

    testWidgets(
      'routes child neuronRef commands with child target prefix and forwards child intents',
      (tester) async {
        final dispatched = <UiCommand>[];
        final intents = <UiIntent>[];
        final repo = FakeScreenRepository(
          childViews: {
            'settings/ai': PublishedScreenView.fromPublishedJson({
              'generation': 1,
              'view': {
                'title': 'AI & Routing',
                'root': {
                  'kind': 'column',
                  'gap': 8,
                  'children': [
                    {
                      'kind': 'toggle',
                      'key': 'toggle:auto',
                      'label': 'Auto route',
                      'isOn': true,
                      'onToggle': {
                        'target': '.',
                        'signal': 'settings.ai.toggle',
                      },
                    },
                    {
                      'kind': 'button',
                      'key': 'btn:child-intent',
                      'label': 'Open Vault Prompt',
                      'intent': {'kind': 'openWindow', 'arg': 'vault-prompt'},
                    },
                  ],
                },
              },
            }),
          },
        );
        addTearDown(repo.close);

        await pumpHost(
          tester,
          parentAppId: 'settings',
          repository: repo,
          onDispatch: dispatched.add,
          onIntent: intents.add,
          rootJson: {
            'kind': 'neuronRef',
            'refKind': 'child',
            'neuronUri': 'settings/ai',
          },
        );

        expect(repo.readChildScreenCalls, hasLength(1));
        expect(repo.readChildScreenCalls.single.parentAppId, 'settings');
        expect(repo.readChildScreenCalls.single.childPath, 'ai');

        await tester.tap(find.text('Auto route'));
        await tester.pump();
        expect(dispatched, hasLength(1));
        expect(dispatched.single.target, 'ai');
        expect(dispatched.single.signal, 'settings.ai.toggle');

        await tester.tap(find.text('Open Vault Prompt'));
        await tester.pump();
        expect(intents, hasLength(1));
        expect(intents.single.kind, 'openWindow');
        expect(intents.single.arg, 'vault-prompt');
      },
    );

    testWidgets(
      'renders fallback empty state when child neuronRef has no repository',
      (tester) async {
        await pumpHost(
          tester,
          onDispatch: (_) {},
          rootJson: {
            'kind': 'neuronRef',
            'refKind': 'child',
            'neuronUri': 'ai',
          },
        );

        expect(find.text('Child screen unavailable'), findsOneWidget);
      },
    );
  });
}
