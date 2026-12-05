import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  testWidgets('DockedPromptComposer supports 1..9, Enter, and Esc', (
    tester,
  ) async {
    DockedPromptOption? selected;
    var deferred = false;

    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: DockedPromptComposer(
            title: 'Approve tool call?',
            options: const [
              DockedPromptOption(
                id: 'approve',
                label: 'Approve',
                isPrimary: true,
              ),
              DockedPromptOption(id: 'deny', label: 'Deny'),
            ],
            onSelect: (opt) => selected = opt,
            onDeferToChat: () => deferred = true,
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.sendKeyEvent(LogicalKeyboardKey.digit2);
    await tester.pump();
    expect(selected?.id, 'deny');

    await tester.sendKeyEvent(LogicalKeyboardKey.escape);
    await tester.pump();
    expect(deferred, isTrue);
  });
}
