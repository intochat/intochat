import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

import 'node_samples.dart';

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
  final themes = <String, ThemeData Function()>{
    'light': () => UiTheme.light('intochat'),
    'dark': () => UiTheme.dark('intochat'),
  };
  for (final kind in const ['column', 'row', 'card', 'button']) {
    for (final theme in themes.entries) {
      final name = 'node_${kind}_${theme.key}';
      test(
        '$name golden is 480x240',
        () => _expectGoldenSize('test/nodes/goldens/$name.png', 480, 240),
      );
    }
  }
  if (!Platform.isWindows) {
    return;
  }
  for (final kind in const ['column', 'row', 'card', 'button']) {
    for (final theme in themes.entries) {
      final name = 'node_${kind}_${theme.key}';
      testWidgets(name, (tester) async {
        tester.view.physicalSize = const Size(480, 240);
        tester.view.devicePixelRatio = 1;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);
        await tester.pumpWidget(
          MaterialApp(
            debugShowCheckedModeBanner: false,
            theme: theme.value(),
            home: Material(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: ViewHost(
                  kind: 'view',
                  name: 'local/apps/sample/view',
                  overrides: ViewHostOverrides(
                    knowsApp: (_) => false,
                    load: (kind, name) async => PublishedViewPayload.fromJson({
                      'generation': 1,
                      'view': {'title': kind, 'root': nodeSamples[kind]},
                    }),
                    watch: (kind, name) => const Stream.empty(),
                    onAction: (event) async => null,
                  ),
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();
        await expectLater(
          find.byType(MaterialApp),
          matchesGoldenFile('goldens/$name.png'),
        );
      }, tags: ['golden']);
    }
  }
}
