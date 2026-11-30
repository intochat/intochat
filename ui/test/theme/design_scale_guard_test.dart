import 'dart:io';

import 'package:flutter_test/flutter_test.dart';

/// The DESIGN.md type scale is closed: page title 30, hero 28, sheet 20,
/// card title 15, body 14, help 13.5, secondary 13, caption 12.5, label 12,
/// group label 11.5. Any other literal size is a bug.
const _typeScale = {
  '11.5',
  '12',
  '12.5',
  '13',
  '13.5',
  '14',
  '15',
  '20',
  '28',
  '30',
};

/// Colours are tokens (src/theme). These files still hold literal colours from
/// before the pattern layer; they may only shrink. Owner: Vladyslav Horbachov,
/// tracked with item #817 (move each palette into src/theme, then drop it here).
const _legacyColourFiles = {
  'lib/src/design/app_tile.dart',
  'lib/src/design/brain_scene_3d.dart',
  'lib/src/flame/flame_prefabs.dart',
  'lib/src/flame/flame_nodes.dart',
  'lib/src/flame/scene_game.dart',
  'lib/src/widgets/ino/ino_orb_v2.dart',
  'lib/desktop/os_bar.dart',
  'lib/desktop/presence_layer.dart',
  'lib/desktop/command_palette.dart',
  'lib/desktop/desktop_bar_popovers.dart',
  'lib/desktop/live_desktop_shell.dart',
  'lib/desktop/smart_desktop.dart',
  'lib/desktop/app_catalog_launcher.dart',
  'lib/workspace/spatial_app_canvas.dart',
};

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
