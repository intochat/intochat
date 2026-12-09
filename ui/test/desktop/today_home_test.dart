import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/today_home.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

Widget _wrap(Widget child) => MaterialApp(
  theme: UiThemeSeeds.warmPaper.toThemeData(),
  home: Scaffold(body: child),
);

void main() {
  testWidgets('TodayHome gathers needs you, live work and stages at 390x844', (
    tester,
  ) async {
    await tester.binding.setSurfaceSize(const Size(390, 844));
    addTearDown(() => tester.binding.setSurfaceSize(null));

    var opened = 0;
    await tester.pumpWidget(
      _wrap(
        TodayHome(
          onOpenStage: () => opened++,
          onOpenChat: () {},
          onOpenApps: () {},
          onOpenSettings: () {},
        ),
      ),
    );
    await tester.pump();

    expect(find.text('Today'), findsOneWidget);
    expect(find.text('Needs you'), findsOneWidget);
    expect(find.text('Live now'), findsOneWidget);
    expect(find.text('Spaces'), findsOneWidget);
    expect(find.textContaining('Ino'), findsWidgets);

    await tester.ensureVisible(find.text('Open stage'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Open stage'));
    expect(opened, 1);
    expect(tester.takeException(), isNull);
  });
}
