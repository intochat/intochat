import 'dart:io';

import 'package:flutter_test/flutter_test.dart';

import '../../tool/verify_ui_purity.dart';

void main() {
  test('ui/lib and ui/test enforce sovereign UI purity and strict layer boundaries via Dart AST', () {
    final violations = verifyUiPurity(Directory.current);
    expect(violations, isEmpty, reason: violations.join('\n'));
  });

  test(
    'AST purity checker ignores comments and catches multi-line imports',
    () {
      const materialPkg =
          'package:'
          'flutter/material.dart';
      const cupertinoPkg =
          'package:'
          'flutter/cupertino.dart';
      const mixPkg =
          'package:'
          'mix/mix.dart';

      const commentOnly =
          '''
// import '$materialPkg';
/* import '$cupertinoPkg'; */
/// import '$mixPkg';
import 'package:flutter/widgets.dart';
''';
      expect(
        checkDartSourcePurity('lib/theme/sample.dart', commentOnly),
        isEmpty,
      );

      const multilineViolation =
          '''
import
    '$materialPkg';
import
    '../features/chat/chat_screen.dart';
''';
      final violations = checkDartSourcePurity(
        'lib/theme/sample.dart',
        multilineViolation,
      );
      expect(violations, contains('lib/theme/sample.dart imports Material'));
      expect(
        violations,
        contains(
          'lib/theme/sample.dart (theme) illegally imports ../features/chat/chat_screen.dart',
        ),
      );
    },
  );
}
