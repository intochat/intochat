import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  testWidgets(
    'IcChatComposer suppresses outer dismiss chrome when popoverHasOwnChrome is true',
    (tester) async {
      Widget buildHarness({required bool popoverHasOwnChrome}) {
        return IcRootApp(
          themeOverride: IcThemeData.obsidianInk(),
          home: Center(
            child: IcChatComposer(
              popoverOpen: true,
              popoverHasOwnChrome: popoverHasOwnChrome,
              onDismissPopover: () {},
              popoverContent: const SizedBox(
                key: ValueKey('inner-picker'),
                width: 320,
                height: 180,
                child: Text('Custom Picker Chrome'),
              ),
            ),
          ),
        );
      }

      await tester.pumpWidget(buildHarness(popoverHasOwnChrome: false));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('inner-picker')), findsOneWidget);
      final iconsWithOuterChrome = find.byType(IcIcon).evaluate().length;

      await tester.pumpWidget(buildHarness(popoverHasOwnChrome: true));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('inner-picker')), findsOneWidget);
      final iconsWithoutOuterChrome = find.byType(IcIcon).evaluate().length;

      expect(
        iconsWithoutOuterChrome,
        lessThan(iconsWithOuterChrome),
        reason: 'popoverHasOwnChrome: true must omit the outer close X button',
      );
    },
  );
}
