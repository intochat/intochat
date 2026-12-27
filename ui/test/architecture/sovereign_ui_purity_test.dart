import 'dart:io';

import 'package:flutter_test/flutter_test.dart';

void main() {
  test(
    'ui/lib and ui/test enforce sovereign UI purity and strict layer boundaries',
    () {
      final pubspec = File('pubspec.yaml').readAsStringSync();
      expect(pubspec, contains('uses-material-design: false'));
      expect(pubspec, isNot(contains('\n  mix:')));
      expect(pubspec, isNot(contains('\n  gpt_markdown:')));

      final violations = <String>[];
      final importRegex = RegExp(
        r'''^\s*(?:import|export)\s+['"]([^'"]+)['"]''',
        multiLine: true,
      );

      for (final root in [Directory('lib'), Directory('test')]) {
        for (final entity in root.listSync(recursive: true)) {
          if (entity is! File || !entity.path.endsWith('.dart')) continue;
          final norm = entity.path.replaceAll('\\', '/');
          if (norm.contains('/wire/generated/') || norm.endsWith('.g.dart')) {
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
          if (norm.startsWith('lib/') &&
              (norm.contains('_v5_') || norm.contains('_v8_'))) {
            violations.add('$norm uses forbidden historical v5/v8 slice naming');
          }

          // Strict 1-way layer boundaries:
          // lib/theme/** -> zero imports from controls/, wire/, runtime/, shell/, features/
          if (norm.startsWith('lib/theme/')) {
            for (final m in importRegex.allMatches(text)) {
              final uri = m.group(1)!;
              if (RegExp(r'(^|/)(controls|wire|runtime|shell|features)/')
                  .hasMatch(uri)) {
                violations.add('$norm (theme) illegally imports $uri');
              }
            }
          }
          // lib/controls/** -> zero imports from wire/, runtime/, shell/, features/
          if (norm.startsWith('lib/controls/')) {
            for (final m in importRegex.allMatches(text)) {
              final uri = m.group(1)!;
              if (RegExp(r'(^|/)(wire|runtime|shell|features)/')
                  .hasMatch(uri)) {
                violations.add('$norm (controls) illegally imports $uri');
              }
            }
          }
        }
      }
      expect(violations, isEmpty, reason: violations.join('\n'));
    },
  );
}
