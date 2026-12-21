import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';

Future<void> testExecutable(FutureOr<void> Function() testMain) async {
  TestWidgetsFlutterBinding.ensureInitialized();
  final root = Directory.current.path;
  Future<void> load(String family, String path, {bool bundled = true}) async {
    final file = File(bundled ? '$root/$path' : path);
    if (!file.existsSync()) {
      if (!bundled) return;
      throw StateError(
        'Bundled font missing for "$family": ${file.path}. '
        'Goldens and text metrics need the files under ui/assets/fonts.',
      );
    }
    final loader = FontLoader(family)
      ..addFont(file.readAsBytes().then(ByteData.sublistView));
    await loader.load();
  }

  final flutterRoot = Platform.environment['FLUTTER_ROOT'];
  if (flutterRoot != null) {
    await load(
      'MaterialIcons',
      '$flutterRoot/bin/cache/artifacts/material_fonts/MaterialIcons-Regular.otf',
      bundled: false,
    );
  }
  final lucide = _packageRoot(root, 'lucide_icons_flutter');
  if (lucide != null) {
    await load(
      'packages/lucide_icons_flutter/Lucide',
      '$lucide/assets/lucide.ttf',
      bundled: false,
    );
  }
  await testMain();
}

String? _packageRoot(String start, String package) {
  for (Directory? dir = Directory(start); dir != null;) {
    final config = File('${dir.path}/.dart_tool/package_config.json');
    if (config.existsSync()) {
      final packages =
          (jsonDecode(config.readAsStringSync())
                  as Map<Object?, Object?>)['packages']
              as List<Object?>;
      for (final entry in packages.cast<Map<Object?, Object?>>()) {
        if (entry['name'] == package) {
          return config.parent.uri
              .resolve(entry['rootUri'] as String)
              .toFilePath();
        }
      }
      return null;
    }
    final parent = dir.parent;
    dir = parent.path == dir.path ? null : parent;
  }
  return null;
}
