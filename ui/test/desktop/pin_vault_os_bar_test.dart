import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/bar/os_bar.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  testWidgets(
    'OsBar renders zero-secret PinVault UiStatusChip for Locked and Unlocked in RAM states',
    (tester) async {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      // 1. Null snapshot hides chip cleanly
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.dark('fluent-acrylic'),
          home: const Scaffold(body: OsBar()),
        ),
      );
      expect(find.byKey(const ValueKey('os-bar-pin-vault-chip')), findsNothing);

      // 2. All locked entries -> idle StatusChip with lock count
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.dark('fluent-acrylic'),
          home: const Scaffold(
            body: OsBar(
              pinVaultStatus: PinVaultStatusSnapshot(
                version: 1,
                entries: [
                  PinVaultEntryMeta(
                    name: 'ci-gate',
                    receiverPresent: true,
                    unlockedInRam: false,
                  ),
                  PinVaultEntryMeta(
                    name: 'deploy-key',
                    receiverPresent: false,
                    unlockedInRam: false,
                  ),
                ],
              ),
            ),
          ),
        ),
      );
      expect(
        find.byKey(const ValueKey('os-bar-pin-vault-chip')),
        findsOneWidget,
      );
      expect(find.text('Locked (2)'), findsOneWidget);

      // 3. Unlocked in RAM -> done StatusChip with RAM count
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.dark('fluent-acrylic'),
          home: const Scaffold(
            body: OsBar(
              pinVaultStatus: PinVaultStatusSnapshot(
                version: 1,
                entries: [
                  PinVaultEntryMeta(
                    name: 'ci-gate',
                    receiverPresent: true,
                    unlockedInRam: true,
                  ),
                  PinVaultEntryMeta(
                    name: 'deploy-key',
                    receiverPresent: true,
                    unlockedInRam: true,
                  ),
                ],
              ),
            ),
          ),
        ),
      );
      expect(
        find.byKey(const ValueKey('os-bar-pin-vault-chip')),
        findsOneWidget,
      );
      expect(find.text('Unlocked in RAM (2/2)'), findsOneWidget);
    },
  );
}
