import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_chat_bubble.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_banner.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_chat_composer.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

final class _FlakyDispatchRepo implements ScreenRepository {
  _FlakyDispatchRepo(this._view);

  final PublishedScreenView _view;
  bool shouldFail = true;
  final List<UiCommand> dispatched = [];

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
    if (shouldFail) {
      throw StateError('Network timeout');
    }
  }
}

void main() {
  testWidgets(
    'ChatBubbleUiNode parses and renders failed bubble with Retry and Edit actions',
    (tester) async {
      final dispatched = <UiCommand>[];
      final node = UiNode.parse({
        'kind': 'chatBubble',
        'key': 'msg:failed:c1',
        'role': 'user',
        'text': 'Please summarize Q4 results',
        'failed': true,
        'errorText': 'Gateway unavailable',
        'attachments': ['q4.pdf', 'notes.md'],
        'onRetry': {
          'target': '.',
          'signal': 'chat.screen.retry-failed-send',
          'args': {'value': 'c1'},
        },
        'onEdit': {
          'target': '.',
          'signal': 'chat.screen.edit-failed-send',
          'args': {'value': 'c1'},
        },
      });

      await tester.pumpWidget(
        IcRootApp(
          title: 'Test',
          home: IcViewHost(node: node, onDispatch: dispatched.add),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.byType(IcChatBubble), findsOneWidget);
      expect(find.text('Please summarize Q4 results'), findsOneWidget);
      expect(find.text('Gateway unavailable'), findsOneWidget);
      expect(find.text('q4.pdf'), findsOneWidget);
      expect(find.text('notes.md'), findsOneWidget);
      expect(find.byKey(const ValueKey('chat-bubble-retry')), findsOneWidget);
      expect(find.byKey(const ValueKey('chat-bubble-edit')), findsOneWidget);

      await tester.tap(find.byKey(const ValueKey('chat-bubble-retry')));
      await tester.pump();
      expect(dispatched.last.signal, 'chat.screen.retry-failed-send');

      await tester.tap(find.byKey(const ValueKey('chat-bubble-edit')));
      await tester.pump();
      expect(dispatched.last.signal, 'chat.screen.edit-failed-send');
    },
  );

  testWidgets(
    'IcChatComposer restores failed draft into empty and non-empty composers without overwriting',
    (tester) async {
      String? composerValue;
      late StateSetter rebuild;

      await tester.pumpWidget(
        IcRootApp(
          title: 'Composer Test',
          home: StatefulBuilder(
            builder: (context, setState) {
              rebuild = setState;
              return IcChatComposer(value: composerValue, onSubmit: (_) {});
            },
          ),
        ),
      );
      await tester.pumpAndSettle();

      // 1. Restore into empty composer.
      rebuild(() => composerValue = 'Restored failed prompt');
      await tester.pump();
      final editable1 = tester.widget<EditableText>(find.byType(EditableText));
      expect(editable1.controller.text, 'Restored failed prompt');

      // 2. User types a newer draft, then restores another failed send.
      await tester.enterText(find.byType(EditableText), 'My newer draft');
      await tester.pump();
      rebuild(() => composerValue = 'Earlier failed message');
      await tester.pump();

      final editable2 = tester.widget<EditableText>(find.byType(EditableText));
      expect(
        editable2.controller.text,
        'My newer draft\nEarlier failed message',
      );
    },
  );

  testWidgets(
    'NeuronWindowScreen banner Try again resends the failed chat.screen.send command',
    (tester) async {
      const view = PublishedScreenView(
        title: 'IntoChat',
        generation: 1,
        root: ColumnUiNode(
          children: [
            ChatComposerUiNode(
              key: 'composer:chat',
              placeholder: 'Ask anything…',
              onSubmit: UiCommand(target: '.', signal: 'chat.screen.send'),
            ),
          ],
          gap: 8,
          padding: 8,
        ),
      );
      final repo = _FlakyDispatchRepo(view);

      await tester.pumpWidget(
        IcRootApp(
          title: 'Test',
          home: NeuronWindowScreen(appId: 'ino', repository: repo),
        ),
      );
      await tester.pumpAndSettle();

      await tester.enterText(find.byType(EditableText), 'Resend me please');
      await tester.tap(find.text('Send'));
      await tester.pumpAndSettle();

      expect(find.byType(IcBanner), findsOneWidget);
      expect(
        find.byKey(const ValueKey('friendly-error-retry')),
        findsOneWidget,
      );
      expect(repo.dispatched, hasLength(1));
      expect(repo.dispatched.first.signal, 'chat.screen.send');
      expect(repo.dispatched.first.value, 'Resend me please');

      // Now succeed on retry.
      repo.shouldFail = false;
      await tester.tap(find.byKey(const ValueKey('friendly-error-retry')));
      await tester.pumpAndSettle();

      expect(repo.dispatched, hasLength(2));
      expect(repo.dispatched.last.signal, 'chat.screen.send');
      expect(repo.dispatched.last.value, 'Resend me please');
      expect(find.byType(IcBanner), findsNothing);
    },
  );
}
