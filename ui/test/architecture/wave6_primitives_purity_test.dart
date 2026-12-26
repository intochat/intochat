import 'dart:io';

import 'package:flutter_test/flutter_test.dart';

void main() {
  test(
    'Wave 6 ratchet: zero material.dart imports in lib/src/primitives/**',
    () {
      final dir = Directory('lib/src/primitives');
      expect(dir.existsSync(), isTrue);
      final offenders = <String>[];
      for (final file in dir.listSync(recursive: true).whereType<File>()) {
        if (!file.path.endsWith('.dart')) continue;
        final lines = file.readAsLinesSync();
        for (var i = 0; i < lines.length; i++) {
          if (lines[i].contains('package:flutter/material.dart')) {
            offenders.add('${file.path}:${i + 1}: ${lines[i].trim()}');
          }
        }
      }
      expect(offenders, isEmpty, reason: offenders.join('\n'));
    },
  );

  test('Wave 6 ratchet: zero // ignore: suppressions and zero ui_kit_ keys in lib/**', () {
    final dir = Directory('lib');
    expect(dir.existsSync(), isTrue);
    final offenders = <String>[];
    for (final file in dir.listSync(recursive: true).whereType<File>()) {
      if (!file.path.endsWith('.dart')) continue;
      final lines = file.readAsLinesSync();
      for (var i = 0; i < lines.length; i++) {
        final line = lines[i];
        if (line.contains('// ignore:')) {
          offenders.add('${file.path}:${i + 1}: // ignore: -> ${line.trim()}');
        }
        if (line.contains('ui_kit_')) {
          offenders.add('${file.path}:${i + 1}: ui_kit_ -> ${line.trim()}');
        }
      }
    }
    expect(offenders, isEmpty, reason: offenders.join('\n'));
  });
}
