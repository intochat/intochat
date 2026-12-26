import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/chat_empty_hero.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/chat_turn_telemetry_cards.dart';
import 'package:intochat_os_flutter_shell/workspace/standalone_windows.dart';

Widget _wrap(Widget child, {Size size = const Size(800, 600)}) {
  return MaterialApp(
    theme: UiThemeSeeds.fromStoredTheme('slate', brightness: Brightness.dark)
        .toThemeData(),
    home: MediaQuery(
      data: MediaQueryData(size: size),
      child: SizedBox(width: size.width, height: size.height, child: child),
    ),
  );
}

void main() {
  testWidgets('FloatingCompanionWindow renders inside 148x164 with zero overflow', (tester) async {
    await tester.binding.setSurfaceSize(const Size(148, 164));
    addTearDown(() => tester.binding.setSurfaceSize(null));

    await tester.pumpWidget(_wrap(const FloatingCompanionWindow(), size: const Size(148, 164)));
    await tester.pump();

    expect(find.text('Ino'), findsOneWidget);
    expect(find.text('Ready'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('StandaloneConsoleWindow renders input and submits command', (tester) async {
    String? submitted;
    await tester.pumpWidget(
      _wrap(
        StandaloneConsoleWindow(
          onSubmit: (v) => submitted = v,
          onDismiss: () {},
        ),
      ),
    );
    await tester.enterText(find.byType(TextField), 'Open GridCraft');
    await tester.testTextInput.receiveAction(TextInputAction.done);
    await tester.pump();

    expect(submitted, 'Open GridCraft');
  });

  testWidgets('ChatInoEmptyHero shows clean prompt without jargon starter cards', (tester) async {
    await tester.pumpWidget(
      _wrap(
        Scaffold(
          body: ChatInoEmptyHero(singleColumn: false, onPickPrompt: (_) {}),
        ),
      ),
    );
    expect(find.text('How can I help?'), findsOneWidget);
    expect(find.textContaining('PIN-Vault'), findsNothing);
  });

  testWidgets('ThinkingTraceCard and ToolCallCard render live telemetry', (tester) async {
    await tester.pumpWidget(
      _wrap(
        const Scaffold(
          body: Column(
            children: [
              ThinkingTraceCard(text: 'Checking CSV rows', isStreaming: true),
              ToolCallCard(
                toolName: 'gridcraft_export_xlsx',
                status: 'completed',
                outputPreview: 'Saved q1_sales.xlsx',
              ),
            ],
          ),
        ),
      ),
    );
    expect(find.text('Thinking…'), findsOneWidget);
    expect(find.text('gridcraft_export_xlsx'), findsOneWidget);
    expect(find.text('Saved q1_sales.xlsx'), findsOneWidget);
  });
}
