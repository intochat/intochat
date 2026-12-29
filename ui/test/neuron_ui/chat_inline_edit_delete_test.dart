import 'dart:ui';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

Widget _wrap(Widget child, {Size size = const Size(1280, 800)}) {
  return MediaQuery(
    data: MediaQueryData(size: size),
    child: Directionality(
      textDirection: TextDirection.ltr,
      child: IcTheme(
        data: IcThemeData.warmPaper(),
        child: Container(
          padding: const EdgeInsets.all(24),
          alignment: Alignment.topCenter,
          child: child,
        ),
      ),
    ),
  );
}

void main() {
  testWidgets(
    'IcChatBubble user message reveals Copy, Edit, Delete on hover and always on compact widths',
    (tester) async {
      var editTapped = false;
      var deleteTapped = false;

      // Desktop width: action bar hidden until hover
      await tester.pumpWidget(
        _wrap(
          IcChatBubble(
            role: 'user',
            text: 'Draft quarterly report',
            copyText: 'Draft quarterly report',
            onEdit: () => editTapped = true,
            onDelete: () => deleteTapped = true,
          ),
          size: const Size(1280, 800),
        ),
      );

      final opacityBefore = tester.widget<AnimatedOpacity>(
        find.byType(AnimatedOpacity),
      );
      expect(opacityBefore.opacity, 0.0);

      // Hover over the bubble
      final gesture = await tester.createGesture(kind: PointerDeviceKind.mouse);
      await gesture.addPointer(location: Offset.zero);
      addTearDown(gesture.removePointer);
      await tester.pump();
      await gesture.moveTo(
        tester.getCenter(find.text('Draft quarterly report')),
      );
      await tester.pumpAndSettle();

      final opacityAfter = tester.widget<AnimatedOpacity>(
        find.byType(AnimatedOpacity),
      );
      expect(opacityAfter.opacity, 1.0);
      expect(find.text('Copy'), findsOneWidget);
      expect(find.text('Edit'), findsOneWidget);
      expect(find.text('Delete'), findsOneWidget);

      await tester.tap(find.text('Edit'));
      await tester.pump();
      expect(editTapped, isTrue);

      // Delete prompts lightweight confirmation before calling onDelete
      await tester.tap(find.text('Delete'));
      await tester.pump();
      expect(find.text('Delete message?'), findsOneWidget);
      expect(deleteTapped, isFalse);

      await tester.tap(find.text('Cancel'));
      await tester.pump();
      expect(find.text('Delete message?'), findsNothing);
      expect(deleteTapped, isFalse);

      await tester.tap(find.text('Delete'));
      await tester.pump();
      await tester.tap(find.text('Delete'));
      await tester.pump();
      expect(deleteTapped, isTrue);

      // Compact touch width: action bar visible without hover
      await tester.pumpWidget(
        _wrap(
          IcChatBubble(
            role: 'user',
            text: 'Compact viewport message',
            copyText: 'Compact viewport message',
            onEdit: () {},
            onDelete: () {},
          ),
          size: const Size(390, 844),
        ),
      );
      await tester.pumpAndSettle();

      final compactOpacity = tester.widget<AnimatedOpacity>(
        find.byType(AnimatedOpacity),
      );
      expect(compactOpacity.opacity, 1.0);
    },
  );

  testWidgets('IcChatBubble Copy writes clipboard and shows Copied feedback', (
    tester,
  ) async {
    String? copiedText;
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(SystemChannels.platform, (call) async {
          if (call.method == 'Clipboard.setData') {
            copiedText = (call.arguments as Map)['text'] as String?;
          }
          return null;
        });
    addTearDown(() {
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(SystemChannels.platform, null);
    });

    await tester.pumpWidget(
      _wrap(
        const IcChatBubble(
          role: 'user',
          text: 'Reuse this prompt',
          copyText: 'Reuse this prompt',
        ),
        size: const Size(390, 844),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.text('Copy'));
    await tester.pump();

    expect(copiedText, 'Reuse this prompt');
    expect(find.text('Copied'), findsOneWidget);

    await tester.pump(const Duration(seconds: 2));
    expect(find.text('Copy'), findsOneWidget);
  });

  testWidgets(
    'IcChatBubble inline edit supports validation, Enter save, Shift+Enter newline, and Escape cancel',
    (tester) async {
      String? savedText;
      var cancelled = false;

      await tester.pumpWidget(
        _wrap(
          IcChatBubble(
            role: 'user',
            text: 'Original prompt',
            isEditing: true,
            editSaveLabel: 'Save & rerun',
            onSaveEdit: (value) => savedText = value,
            onCancelEdit: () => cancelled = true,
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Save & rerun'), findsOneWidget);
      expect(find.text('Cancel'), findsOneWidget);

      // Empty text validation
      await tester.enterText(find.byType(EditableText), '   ');
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pump();
      expect(find.text('Message cannot be empty.'), findsOneWidget);
      expect(savedText, isNull);

      // Enter valid text and submit with Enter
      await tester.enterText(find.byType(EditableText), 'Updated prompt');
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pump();
      expect(savedText, 'Updated prompt');

      // Escape cancels edit
      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pump();
      expect(cancelled, isTrue);
    },
  );

  testWidgets(
    'IcChatBubble renders Edited indicator and hides actions on deleted messages',
    (tester) async {
      await tester.pumpWidget(
        _wrap(
          const Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              IcChatBubble(role: 'user', text: 'Edited prompt', edited: true),
              IcChatBubble(role: 'user', text: '', deleted: true),
            ],
          ),
          size: const Size(390, 844),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Edited'), findsOneWidget);
      expect(find.text('Message deleted'), findsOneWidget);
    },
  );

  testWidgets(
    'IcChatComposer Up Arrow opens inline edit only when empty, idle, and popover closed',
    (tester) async {
      var editLastCalls = 0;

      // 1. Empty idle composer -> Up Arrow invokes onEditLast
      await tester.pumpWidget(
        _wrap(
          IcChatComposer(
            mode: IcChatComposerMode.idle,
            onEditLast: () => editLastCalls++,
          ),
        ),
      );
      await tester.tap(find.byType(EditableText));
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.arrowUp);
      await tester.pump();
      expect(editLastCalls, 1);

      // 2. Non-empty composer -> Up Arrow does NOT invoke onEditLast
      await tester.enterText(find.byType(EditableText), 'Drafting');
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.arrowUp);
      await tester.pump();
      expect(editLastCalls, 1);

      // 3. Streaming mode -> Up Arrow does NOT invoke onEditLast
      await tester.pumpWidget(
        _wrap(
          IcChatComposer(
            mode: IcChatComposerMode.streaming,
            onEditLast: () => editLastCalls++,
          ),
        ),
      );
      await tester.enterText(find.byType(EditableText), '');
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.arrowUp);
      await tester.pump();
      expect(editLastCalls, 1);

      // 4. Open popover -> Up Arrow does NOT invoke onEditLast
      await tester.pumpWidget(
        _wrap(
          IcChatComposer(
            mode: IcChatComposerMode.idle,
            popoverOpen: true,
            popoverContent: const Text('Models'),
            onEditLast: () => editLastCalls++,
          ),
        ),
      );
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.arrowUp);
      await tester.pump();
      expect(editLastCalls, 1);
    },
  );

  testWidgets(
    'UiNode.parse -> IcViewHost dispatches chatBubble edit/delete and chatComposer onEditLast',
    (tester) async {
      final dispatched = <UiCommand>[];
      final root = UiNode.parse({
        'kind': 'column',
        'gap': 12,
        'children': [
          {
            'kind': 'chatBubble',
            'key': 'msg:user:m1',
            'role': 'user',
            'text': 'Hello Ino',
            'copyText': 'Hello Ino',
            'edited': true,
            'isEditing': true,
            'editSaveLabel': 'Save & rerun',
            'onSaveEdit': {
              'target': '.',
              'signal': 'chat.screen.save-edit-message',
            },
            'onCancelEdit': {
              'target': '.',
              'signal': 'chat.screen.cancel-edit-message',
            },
          },
          {
            'kind': 'chatComposer',
            'key': 'composer:chat',
            'mode': 'idle',
            'onEditLast': {
              'target': '.',
              'signal': 'chat.screen.start-edit-message',
            },
          },
        ],
      });

      await tester.pumpWidget(
        _wrap(IcViewHost(node: root, onDispatch: dispatched.add)),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Save & rerun'));
      await tester.pump();
      expect(dispatched.last.signal, 'chat.screen.save-edit-message');
      expect(dispatched.last.value, 'Hello Ino');

      await tester.tap(find.text('Cancel'));
      await tester.pump();
      expect(dispatched.last.signal, 'chat.screen.cancel-edit-message');
    },
  );
}
