import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'kit_sheet.dart';

// Reads the PNG IHDR: bytes 16-19 hold the width, 20-23 the height, both
// big-endian. This runs on every platform, so a deleted or resized golden
// fails even where the Windows-only pixel net is skipped.
void _expectGoldenSize(String path, int width, int height) {
  final file = File(path);
  expect(file.existsSync(), isTrue, reason: 'missing golden $path');
  final bytes = file.readAsBytesSync();
  expect(bytes.length, greaterThanOrEqualTo(24), reason: '$path is not a PNG');
  expect(_bigEndian(bytes, 16), width, reason: '$path width');
  expect(_bigEndian(bytes, 20), height, reason: '$path height');
}

int _bigEndian(List<int> bytes, int offset) =>
    (bytes[offset] << 24) |
    (bytes[offset + 1] << 16) |
    (bytes[offset + 2] << 8) |
    bytes[offset + 3];

void main() {
  final cases = <String, ThemeData Function()>{
    'intochat_light': () => UiTheme.light('intochat'),
    'intochat_dark': () => UiTheme.dark('intochat'),
  };
  for (final entry in cases.entries) {
    test(
      'kit sheet ${entry.key} golden is 1280x900',
      () => _expectGoldenSize('test/goldens/kit_${entry.key}.png', 1280, 900),
    );
  }
  if (!Platform.isWindows) {
    return;
  }
  for (final entry in cases.entries) {
    testWidgets('kit sheet ${entry.key}', (tester) async {
      tester.view.physicalSize = const Size(1280, 900);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      // flutter_test draws shadows unblurred by default; goldens need the
      // real Figma elevation.
      // The framework checks the flag before tear-downs, so reset it here.
      debugDisableShadows = false;
      try {
        await tester.pumpWidget(
          MaterialApp(
            debugShowCheckedModeBanner: false,
            theme: entry.value(),
            home: const Material(child: KitSheet()),
          ),
        );
        await tester.pumpAndSettle();
        await tester.tap(find.bySemanticsLabel(KitSheet.menuTrigger));
        await tester.pumpAndSettle();
        await expectLater(
          find.byType(KitSheet),
          matchesGoldenFile('kit_${entry.key}.png'),
        );
        // Let the toast's 4 s timer finish before the test ends.
        await tester.pump(const Duration(seconds: 5));
      } finally {
        debugDisableShadows = true;
      }
    }, tags: ['golden']);
  }
}
