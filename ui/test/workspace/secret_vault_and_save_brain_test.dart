import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/secret_vault_sheet.dart';

void main() {
  test('os://window/secure opens the Secret Vault sheet, never a URL', () {
    final raw = IntentGate.check(
      const IntentNode(
        intentKind: IntentKind.openWindow,
        arg: 'os://window/secure?name=openai&label=OpenAI',
      ),
    );
    expect(raw, {'kind': 'secret-vault', 'name': 'openai', 'label': 'OpenAI'});
    expect(
      ShellActivation.tryFromWireMap(raw!),
      const SecretVaultActivation(name: 'openai', label: 'OpenAI'),
    );
  });

  test('os://window/save-brain starts Save My Brain', () {
    final raw = IntentGate.check(
      const IntentNode(
        intentKind: IntentKind.openWindow,
        arg: 'os://window/save-brain',
      ),
    );
    expect(ShellActivation.tryFromWireMap(raw!), const SaveBrainActivation());
  });

  testWidgets('the vault sheet stores the secret and shows its reference', (
    tester,
  ) async {
    final stored = <String>[];
    await tester.pumpWidget(
      MaterialApp(
        theme: UiTheme.light('warm-paper'),
        home: Scaffold(
          body: SecretVaultSheet(
            initialName: 'openai',
            store: (name, label, value) async {
              stored.add('$name|$label|$value');
              return 'secret://alice/$name';
            },
          ),
        ),
      ),
    );

    await tester.enterText(
      find.byKey(const ValueKey('secret_vault_value')),
      'sk-1',
    );
    await tester.tap(find.byKey(const ValueKey('secret_vault_save')));
    await tester.pumpAndSettle();

    expect(stored, ['openai|openai|sk-1']);
    expect(find.text('Saved as secret://alice/openai'), findsOneWidget);
  });

  testWidgets('closing the sheet while the vault answers is safe', (
    tester,
  ) async {
    final answer = Completer<String>();
    await tester.pumpWidget(
      MaterialApp(
        theme: UiTheme.light('warm-paper'),
        home: Scaffold(
          body: SecretVaultSheet(
            initialName: 'openai',
            store: (name, label, value) => answer.future,
          ),
        ),
      ),
    );
    await tester.enterText(
      find.byKey(const ValueKey('secret_vault_value')),
      'sk-1',
    );
    await tester.tap(find.byKey(const ValueKey('secret_vault_save')));
    await tester.pump();

    await tester.pumpWidget(const SizedBox.shrink());
    answer.complete('secret://alice/openai');
    await tester.pump();

    expect(tester.takeException(), isNull);
  });

  testWidgets('a guest refusal asks for Save My Brain', (tester) async {
    var claimed = false;
    await tester.pumpWidget(
      MaterialApp(
        theme: UiTheme.light('warm-paper'),
        home: Scaffold(
          body: SecretVaultSheet(
            initialName: 'openai',
            onClaimRequired: () => claimed = true,
            store: (name, label, value) async => throw UiRequestException(
              'POST',
              '/secrets/try-1',
              428,
              '{"requiresClaim":true}',
            ),
          ),
        ),
      ),
    );

    await tester.enterText(
      find.byKey(const ValueKey('secret_vault_value')),
      'sk-1',
    );
    await tester.tap(find.byKey(const ValueKey('secret_vault_save')));
    await tester.pumpAndSettle();

    expect(claimed, isTrue);
    expect(find.textContaining('Save My Brain'), findsOneWidget);
  });
}
