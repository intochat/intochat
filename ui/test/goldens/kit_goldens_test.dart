import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'kit_sheet.dart';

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
        await tester.pump(const Duration(seconds: 5));
      } finally {
        debugDisableShadows = true;
      }
    }, tags: ['golden']);
  }
}
