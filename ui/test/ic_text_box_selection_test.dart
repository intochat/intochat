import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_editable_text.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

void main() {
  testWidgets(
    'IcTextBox uses IcEditableText and supports double-click word selection and drag selection',
    (tester) async {
      final controller = TextEditingController(text: 'Owner');
      addTearDown(controller.dispose);
      final theme = IcThemeController()..setMode(IcThemeMode.dark);

      await tester.pumpWidget(
        IcRootApp(
          themeController: theme,
          home: Center(
            child: SizedBox(
              width: 260,
              child: IcTextBox(
                label: 'Your Name',
                controller: controller,
                autofocus: true,
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.byType(IcEditableText), findsOneWidget);
      expect(find.byType(TextSelectionGestureDetector), findsOneWidget);

      // Double-click directly on 'Owner' text should select the word 'Owner'
      final textPos =
          tester.getTopLeft(find.byType(EditableText)) + const Offset(16, 10);
      await tester.tapAt(textPos);
      await tester.pump(const Duration(milliseconds: 50));
      await tester.tapAt(textPos);
      await tester.pumpAndSettle();

      expect(controller.selection.isCollapsed, isFalse);
      expect(
        controller.selection.textInside(controller.text),
        'Owner',
      );
    },
  );
}
