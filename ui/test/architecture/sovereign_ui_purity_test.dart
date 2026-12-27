import 'dart:io';

import 'package:flutter_test/flutter_test.dart';

void main() {
  test(
    'ui/lib and ui/test have zero Material, Cupertino, Mix, or part-of bloat',
    () {
      final pubspec = File('pubspec.yaml').readAsStringSync();
      expect(pubspec, contains('uses-material-design: false'));
      expect(pubspec, isNot(contains('\n  mix:')));
      expect(pubspec, isNot(contains('\n  gpt_markdown:')));

      final violations = <String>[];
      for (final root in [Directory('lib'), Directory('test')]) {
        for (final entity in root.listSync(recursive: true)) {
          if (entity is! File || !entity.path.endsWith('.dart')) continue;
          final norm = entity.path.replaceAll('\\', '/');
          if (norm.contains('/src/generated/') || norm.endsWith('.g.dart')) {
            continue;
          }

          final text = entity.readAsStringSync();
          if (RegExp(
            r'''^\s*import\s+['"]package:flutter/material\.dart['"]''',
            multiLine: true,
          ).hasMatch(text)) {
            violations.add('$norm imports Material');
          }
          if (RegExp(
            r'''^\s*import\s+['"]package:flutter/cupertino\.dart['"]''',
            multiLine: true,
          ).hasMatch(text)) {
            violations.add('$norm imports Cupertino');
          }
          if (RegExp(
            r'''^\s*import\s+['"]package:mix/''',
            multiLine: true,
          ).hasMatch(text)) {
            violations.add('$norm imports Mix');
          }
          if (norm.startsWith('lib/') &&
              RegExp(r'^part of\s', multiLine: true).hasMatch(text)) {
            violations.add('$norm uses forbidden part-of shredding');
          }
          final lineCount = text.split('\n').length;
          if (norm.startsWith('lib/') && lineCount > 500) {
            violations.add('$norm exceeds 500 LOC ($lineCount)');
          }
        }
      }
      expect(violations, isEmpty, reason: violations.join('\n'));
    },
  );
}
