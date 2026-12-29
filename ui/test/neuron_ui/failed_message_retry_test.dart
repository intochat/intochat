import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

final class _RecordingChatRepo implements ScreenRepository {
  _RecordingChatRepo(this.view);
  final PublishedScreenView view;
  final List<UiCommand> dispatched = [];

  @override
  Future<PublishedScreenView> readScreen(String appId) async => view;

  @override
  Future<PublishedScreenView> readChildScreen(
    String appId,
    String childPath,
  ) async => view;

  @override
  Future<void> dispatch(String appId, UiCommand command) async {
    dispatched.add(command);
  }
}

PublishedScreenView _buildFailedChatView() {
  return PublishedScreenView(
    generation: 1,
    title: 'IntoChat',
    root: UiNode.parse({
      'kind': 'dockPanel',
      'key': 'dock:chat',
      'top': {
        'kind': 'headerBar',
        'key': 'header:chat',
        'title': 'Q4 Forecast',
      },
      'center': {
        'kind': 'scrollViewer',
        'key': 'sv:timeline',
        'maxContentWidth': 760,
        'padding': 24,
        'child': {
          'kind': 'column',
          'gap': 18,
          'children': [
            {
              'kind': 'banner',
              'key': 'banner:chat-error',
              'title': 'Message not sent',
              'message': 'Could not reach the server. Check your connection and try again.',
              'tone': 'error',
              'action': {
                'kind': 'button',
                'key': 'btn:banner-retry',
                'label': 'Retry',
                'variant': 'secondary',
                'icon': 'refresh-cw',
                'size': 'sm',
                'command': {
                  'target': '.',
                  'signal': 'chat.screen.retry-message',
                  'args': {'value': 'cm-42'},
                },
              },
            },
            {
              'kind': 'chatBubble',
              'key': 'msg:pending:cm-42',
              'role': 'user',
              'text': 'Please summarize the attached Q4 forecast.',
              'failed': true,
              'errorText': 'Could not reach the server. Check your connection and try again.',
              'attachments': ['q4-forecast.xlsx', 'notes.md'],
              'actions': [
                {
                  'kind': 'button',
                  'key': 'btn:retry:cm-42',
                  'label': 'Retry',
                  'variant': 'secondary',
                  'icon': 'refresh-cw',
                  'size': 'sm',
                  'command': {
                    'target': '.',
                    'signal': 'chat.screen.retry-message',
                    'args': {'value': 'cm-42'},
                  },
                },
                {
                  'kind': 'button',
                  'key': 'btn:edit:cm-42',
                  'label': 'Edit',
                  'variant': 'ghost',
                  'icon': 'edit-3',
                  'size': 'sm',
                  'command': {
                    'target': '.',
                    'signal': 'chat.screen.edit-failed-message',
                    'args': {'value': 'cm-42'},
                  },
                },
                {
                  'kind': 'button',
                  'key': 'btn:remove:cm-42',
                  'label': 'Remove',
                  'variant': 'dangerSecondary',
                  'icon': 'trash-2',
                  'size': 'sm',
                  'command': {
                    'target': '.',
                    'signal': 'chat.screen.remove-failed-message',
                    'args': {'value': 'cm-42'},
                  },
                },
              ],
            },
          ],
        },
      },
      'bottom': {
        'kind': 'chatComposer',
        'key': 'composer:chat',
        'mode': 'idle',
        'placeholder': 'Ask Ino anything…',
        'modelLabel': 'IntoChat Auto',
        'maxWidth': 760,
      },
    }),
  );
}

void main() {
  for (final theme in [IcThemeData.warmPaper(), IcThemeData.obsidianInk()]) {
    testWidgets(
      'Failed chat bubble renders attachments, error text, and dispatches Retry/Edit/Remove (${theme.brightness})',
      (tester) async {
        tester.view.physicalSize = const Size(1280, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        final repo = _RecordingChatRepo(_buildFailedChatView());
        await tester.pumpWidget(
          Directionality(
            textDirection: TextDirection.ltr,
            child: IcTheme(
              data: theme,
              child: NeuronWindowScreen(appId: 'ino', repository: repo),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(
          find.text('Please summarize the attached Q4 forecast.'),
          findsOneWidget,
        );
        expect(find.text('q4-forecast.xlsx'), findsOneWidget);
        expect(find.text('notes.md'), findsOneWidget);
        expect(
          find.textContaining('Failed to send · Could not reach the server'),
          findsOneWidget,
        );

        final bubbleRetry = find.descendant(
          of: find.byType(IcChatBubble),
          matching: find.text('Retry'),
        );
        final bubbleEdit = find.descendant(
          of: find.byType(IcChatBubble),
          matching: find.text('Edit'),
        );
        final bubbleRemove = find.descendant(
          of: find.byType(IcChatBubble),
          matching: find.text('Remove'),
        );
        final bannerRetry = find.descendant(
          of: find.byType(IcBanner),
          matching: find.text('Retry'),
        );

        await tester.tap(bubbleRetry);
        await tester.tap(bubbleEdit);
        await tester.tap(bubbleRemove);
        await tester.tap(bannerRetry);
        await tester.pump();

        expect(repo.dispatched.map((c) => c.signal).toList(), [
          'chat.screen.retry-message',
          'chat.screen.edit-failed-message',
          'chat.screen.remove-failed-message',
          'chat.screen.retry-message',
        ]);
        expect(tester.takeException(), isNull);
      },
    );
  }

  testWidgets(
    'IcChatComposer restores failed draft without overwriting unsent typed text',
    (tester) async {
      String? value;
      var revision = 0;
      late StateSetter setHostState;

      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.warmPaper(),
            child: StatefulBuilder(
              builder: (_, setState) {
                setHostState = setState;
                return IcChatComposer(
                  value: value,
                  draftRevision: revision,
                  onSubmit: (_) {},
                );
              },
            ),
          ),
        ),
      );

      final editable = tester.widget<EditableText>(find.byType(EditableText));
      editable.controller.text = 'Already typing a follow-up';
      await tester.pump();

      setHostState(() {
        value = 'Restored failed message';
        revision = 1;
      });
      await tester.pump();

      expect(
        editable.controller.text,
        'Already typing a follow-up\nRestored failed message',
      );
      expect(tester.takeException(), isNull);
    },
  );
}
