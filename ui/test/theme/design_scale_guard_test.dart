import 'dart:io';

import 'package:flutter_test/flutter_test.dart';

/// The DESIGN.md / IcFoundation type scale is closed:
/// micro 11, group 11.5, labelSm 12, caption 12.5, compact 13, input 13.5,
/// body 14, documentBody 14.5, cardTitle 15, approvalTitle 16, popoverTitle 17,
/// sheetTitle 20, heroTitle 28, pageTitle 30, displayNum 40.
/// Any other literal size is a bug.
const _typeScale = {
  '11',
  '11.5',
  '12',
  '12.5',
  '13',
  '13.5',
  '14',
  '14.5',
  '15',
  '16',
  '17',
  '20',
  '28',
  '30',
  '40',
};

/// Colours are tokens (src/theme). All legacy literal colours have been migrated.
const _legacyColourFiles = <String>{};

Iterable<(String, String)> _sources() sync* {
  for (final entity in Directory(
    'lib',
  ).listSync(recursive: true).whereType<File>()) {
    final path = entity.path.replaceAll('\\', '/');
    if (!path.endsWith('.dart') || path.contains('/generated/')) continue;
    yield (path, entity.readAsStringSync());
  }
}

void main() {
  test('every literal font size is on the DESIGN type scale', () {
    final size = RegExp(
      r'(?:textStyle|displayStyle|tabularStyle)\(\s*([0-9]+(?:\.[0-9]+)?)|fontSize:\s*([0-9]+(?:\.[0-9]+)?)',
    );
    final offenders = <String>[];
    for (final (path, source) in _sources()) {
      for (final m in size.allMatches(source)) {
        final raw = (m.group(1) ?? m.group(2))!;
        final value = raw.endsWith('.0')
            ? raw.substring(0, raw.length - 2)
            : raw;
        if (!_typeScale.contains(value)) {
          offenders.add('$path: $value');
        }
      }
    }
    expect(
      offenders,
      isEmpty,
      reason: 'Off-scale font sizes:\n${offenders.join('\n')}',
    );
  });

  test(
    'no literal Color(0x… outside src/theme, except the shrinking legacy list',
    () {
      final offenders = <String>[];
      final stillListed = <String>{};
      for (final (path, source) in _sources()) {
        if (path.startsWith('lib/src/theme/')) continue;
        if (!source.contains('Color(0x')) continue;
        if (_legacyColourFiles.contains(path)) {
          stillListed.add(path);
          continue;
        }
        offenders.add(path);
      }
      expect(
        offenders,
        isEmpty,
        reason: 'Literal colours outside src/theme:\n${offenders.join('\n')}',
      );
      // A file that no longer holds a literal colour leaves the list.
      expect(
        _legacyColourFiles.difference(stillListed),
        isEmpty,
        reason: 'Drop these from the legacy list.',
      );
    },
  );
}
