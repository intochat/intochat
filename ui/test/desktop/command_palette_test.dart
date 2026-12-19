import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/launcher/command_palette.dart';

void main() {
  testWidgets(
    'the palette lists bar layout and join-call, and has no appearance writer',
    (tester) async {
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(body: CommandPalette(onClose: () {})),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Cycle OS Bar Layout'), findsOneWidget);
      expect(find.text('Join a call'), findsOneWidget);
      expect(find.textContaining('Appearance'), findsNothing);
      expect(find.textContaining('UI Identity'), findsNothing);
    },
  );
}
