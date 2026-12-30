import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_chat_bubble.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_chat_composer.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_editable_text.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

void main() {
  testWidgets(
    'IcChatBubble inline edit uses IcEditableText and saves on button press',
    (tester) async {
      String? saved;
      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.warmPaper(),
            child: IcChatBubble(
              role: 'user',
              text: 'Original prompt',
              isEditing: true,
              editSaveLabel: 'Save & rerun',
              onSaveEdit: (v) => saved = v,
              onCancelEdit: () {},
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.byType(IcEditableText), findsOneWidget);
      await tester.tap(find.text('Save & rerun'));
      await tester.pump();
      expect(saved, 'Original prompt');
    },
  );

  testWidgets(
    'IcChatBubble renders deleted tombstone and IcChatComposer triggers onEditLast on ArrowUp',
    (tester) async {
      var editLastCalled = false;
      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.warmPaper(),
            child: Column(
              children: [
                const IcChatBubble(role: 'user', text: '', deleted: true),
                IcChatComposer(onEditLast: () => editLastCalled = true),
              ],
            ),
          ),
        ),
      );

      expect(find.text('Message deleted'), findsOneWidget);
      await tester.tap(find.byType(IcEditableText));
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.arrowUp);
      await tester.pump();
      expect(editLastCalled, isTrue);
    },
  );
}
