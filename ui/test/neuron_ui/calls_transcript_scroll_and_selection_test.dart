import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/layout/ic_scroll_viewer.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';
import 'package:intochat_os_flutter_shell/wire/parsers/ui_node_parser.dart';

void main() {
  test(
    'UiNodeParser parses stickToBottom on ScrollViewer and selectable on Text',
    () {
      final scroll = UiNodeParser.parse({
        'kind': 'scrollViewer',
        'key': 'scroll:live-transcript',
        'stickToBottom': true,
        'child': {'kind': 'text', 'value': 'Caption line', 'selectable': true},
      });

      expect(scroll, isA<ScrollViewerUiNode>());
      final scrollNode = scroll as ScrollViewerUiNode;
      expect(scrollNode.stickToBottom, isTrue);
      expect(scrollNode.child, isA<TextUiNode>());
      final textNode = scrollNode.child as TextUiNode;
      expect(textNode.selectable, isTrue);
      expect(textNode.value, 'Caption line');
    },
  );

  testWidgets(
    'IcScrollViewer stickToBottom auto-scrolls new items, pauses on scroll up, and resumes at bottom',
    (tester) async {
      Widget buildScroll(int itemCount) => Directionality(
        textDirection: TextDirection.ltr,
        child: Align(
          alignment: Alignment.topLeft,
          child: SizedBox(
            height: 200,
            width: 300,
            child: IcScrollViewer(
              stickToBottom: true,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  for (var i = 0; i < itemCount; i++)
                    SizedBox(height: 50, child: Text('Caption $i')),
                ],
              ),
            ),
          ),
        ),
      );

      await tester.pumpWidget(buildScroll(10));
      await tester.pumpAndSettle();

      final scrollViewFinder = find.byType(SingleChildScrollView);
      final scrollView = tester.widget<SingleChildScrollView>(scrollViewFinder);
      final controller = scrollView.controller!;
      expect(controller.offset, equals(controller.position.maxScrollExtent));
      expect(controller.offset, greaterThan(0));

      // Append a new caption while pinned to bottom -> should auto-scroll to new bottom.
      await tester.pumpWidget(buildScroll(12));
      await tester.pumpAndSettle();
      expect(controller.offset, equals(controller.position.maxScrollExtent));

      // User scrolls upward -> auto-scroll must pause and not fight the user.
      await tester.drag(scrollViewFinder, const Offset(0, 200));
      await tester.pumpAndSettle();
      final offsetAfterScrollUp = controller.offset;
      expect(
        offsetAfterScrollUp,
        lessThan(controller.position.maxScrollExtent),
      );

      await tester.pumpWidget(buildScroll(14));
      await tester.pumpAndSettle();
      expect(controller.offset, equals(offsetAfterScrollUp));

      // User scrolls back to bottom -> auto-scroll resumes for subsequent items.
      controller.jumpTo(controller.position.maxScrollExtent);
      await tester.pumpAndSettle();
      await tester.pumpWidget(buildScroll(16));
      await tester.pumpAndSettle();
      expect(controller.offset, equals(controller.position.maxScrollExtent));
    },
  );

  testWidgets(
    'IcViewHost wraps selectable TextUiNode in SelectableRegion and handles copy intent',
    (tester) async {
      String? copiedClipboard;
      tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
        SystemChannels.platform,
        (call) async {
          if (call.method == 'Clipboard.setData') {
            copiedClipboard = (call.arguments as Map)['text'] as String?;
          }
          return null;
        },
      );
      addTearDown(
        () => tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
          SystemChannels.platform,
          null,
        ),
      );

      UiIntent? receivedIntent;
      final parsedTree = UiNodeParser.parse({
        'kind': 'column',
        'children': [
          {
            'kind': 'text',
            'value': 'Selectable caption text',
            'selectable': true,
          },
          {'kind': 'text', 'value': 'Plain static text'},
          {
            'kind': 'button',
            'key': 'btn:copy-summary',
            'label': 'Copy Markdown',
            'intent': {'kind': 'Copy', 'arg': '### Call Summary'},
          },
        ],
      });
      await tester.pumpWidget(
        IcRootApp(
          themeOverride: IcThemeData.warmPaper(),
          home: IcViewHost(
            node: parsedTree,
            onDispatch: (_) {},
            onIntent: (intent) => receivedIntent = intent,
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.byType(SelectableRegion), findsOneWidget);
      expect(find.text('Selectable caption text'), findsOneWidget);
      expect(find.text('Plain static text'), findsOneWidget);

      await tester.tap(find.text('Copy Markdown'));
      await tester.pumpAndSettle();

      expect(copiedClipboard, '### Call Summary');
      expect(receivedIntent?.kind, 'Copy');
    },
  );
}
