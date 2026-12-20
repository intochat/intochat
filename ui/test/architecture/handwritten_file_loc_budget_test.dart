import 'dart:io';

import 'package:flutter_test/flutter_test.dart';

void main() {
  test('handwritten Dart files in lib/ do not exceed 350 lines', () {
    final libDir = Directory('lib');
    expect(
      libDir.existsSync(),
      isTrue,
      reason: 'Run from the ui/ package root.',
    );

    final offenders = <String>[];
    for (final entity in libDir.listSync(recursive: true, followLinks: false)) {
      if (entity is! File) continue;
      final path = entity.path.replaceAll(r'\', '/');
      if (!path.endsWith('.dart')) continue;
      if (path.contains('/src/generated/') ||
          path.startsWith('lib/src/generated/')) {
        continue;
      }
      if (path.endsWith('.g.dart') ||
          path.endsWith('.freezed.dart') ||
          RegExp(r'\.pb[^/]*\.dart$').hasMatch(path)) {
        continue;
      }
      final lineCount = entity.readAsLinesSync().length;
      if (lineCount > 350) {
        offenders.add('$path ($lineCount lines)');
      }
    }
    offenders.sort();
    expect(
      offenders,
      isEmpty,
      reason:
          'Handwritten lib/ Dart files exceeding 350 LOC:\n${offenders.join('\n')}',
    );
  });
}
