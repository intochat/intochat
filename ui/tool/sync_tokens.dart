import 'dart:convert';
import 'dart:io';

void main(List<String> args) {
  final scriptDir = File.fromUri(Platform.script).parent;
  Directory.current = scriptDir.parent;

  final verifyOnly = args.contains('--verify');
  final jsonFile = File('../sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json');
  final dartTokensFile = File('lib/theme/figcraft_tokens.g.dart');
  final csOutFile = File('../sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs');

  if (!jsonFile.existsSync()) {
    stderr.writeln('TOKEN SYNC FAILED: missing ${jsonFile.path}');
    exit(1);
  }
  if (!dartTokensFile.existsSync()) {
    stderr.writeln('TOKEN SYNC FAILED: missing ${dartTokensFile.path}');
    exit(1);
  }

  final raw = jsonDecode(jsonFile.readAsStringSync()) as Map<String, dynamic>;
  final meta = (raw['meta'] as Map<String, dynamic>?) ?? raw;
  final collections =
      (meta['variableCollections'] as Map<String, dynamic>?) ?? {};
  final variables = (meta['variables'] as Map<String, dynamic>?) ?? {};

  Map<String, dynamic>? findCollection(String name) {
    for (final c in collections.values) {
      if (c is Map<String, dynamic> && c['name'] == name) return c;
    }
    return null;
  }

  final semantic = findCollection('IcSemantic');
  final density = findCollection('IcDensity');
  final foundation = findCollection('IcFoundation');
  final typography = findCollection('IcTypography');

  if (semantic == null ||
      density == null ||
      foundation == null ||
      typography == null) {
    stderr.writeln(
      'TOKEN SYNC FAILED: figcraft_variables.json must contain IcFoundation, IcDensity, IcSemantic, IcTypography.',
    );
    exit(1);
  }

  final semanticModes = [
    for (final m in (semantic['modes'] as List<dynamic>))
      (m as Map<String, dynamic>)['name'] as String,
  ];
  final densityModes = [
    for (final m in (density['modes'] as List<dynamic>))
      ((m as Map<String, dynamic>)['name'] as String).toLowerCase(),
  ];

  final presetIds = <String>[];
  for (final mode in semanticModes) {
    final slug = _modeToPresetSlug(mode);
    if (!presetIds.contains(slug)) presetIds.add(slug);
  }

  final foundationId = foundation['id'] as String;
  final foundationModeId =
      ((foundation['modes'] as List<dynamic>).first
              as Map<String, dynamic>)['modeId']
          as String;
  final spaces = <String, num>{};
  for (final v in variables.values) {
    if (v is! Map<String, dynamic>) continue;
    if (v['variableCollectionId'] != foundationId) continue;
    final name = v['name'] as String? ?? '';
    if (!name.startsWith('space/')) continue;
    final val = (v['valuesByMode'] as Map<String, dynamic>?)?[foundationModeId];
    if (val is num) {
      spaces[name.substring('space/'.length)] = val;
    }
  }

  final typoId = typography['id'] as String;
  final typoModeId =
      ((typography['modes'] as List<dynamic>).first
              as Map<String, dynamic>)['modeId']
          as String;
  final fonts = <String, String>{};
  for (final v in variables.values) {
    if (v is! Map<String, dynamic>) continue;
    if (v['variableCollectionId'] != typoId) continue;
    final name = v['name'] as String? ?? '';
    if (!name.startsWith('font/')) continue;
    final val = (v['valuesByMode'] as Map<String, dynamic>?)?[typoModeId];
    if (val is String) {
      fonts[name.substring('font/'.length)] = val;
    }
  }

  final generated = _renderCSharp(
    semanticModes: semanticModes,
    presetIds: presetIds,
    densityModes: densityModes,
    spaces: spaces,
    fonts: fonts,
  );

  if (verifyOnly) {
    final errors = <String>[];
    final dartText = dartTokensFile.readAsStringSync();
    for (var i = 0; i < semanticModes.length; i++) {
      final cls = i == 0 ? 'IcSemantic' : 'IcSemantic${semanticModes[i]}';
      if (!dartText.contains('abstract final class $cls {')) {
        errors.add('Missing Dart token class $cls in ${dartTokensFile.path}');
      }
    }
    if (dartText.contains('Color(0xFF000000)')) {
      errors.add(
        'Placeholder Color(0xFF000000) found in ${dartTokensFile.path}',
      );
    }
    if (!csOutFile.existsSync()) {
      errors.add('Missing generated C# file ${csOutFile.path}');
    } else {
      final existing = csOutFile.readAsStringSync().replaceAll('\r\n', '\n');
      if (existing != generated) {
        errors.add(
          '${csOutFile.path} is out of sync with figcraft_variables.json. Run: dart run tool/sync_tokens.dart',
        );
      }
    }
    if (errors.isNotEmpty) {
      for (final e in errors) {
        stderr.writeln('TOKEN VERIFY FAILED: $e');
      }
      exit(1);
    }
    stdout.writeln(
      'Design token parity verified (${semanticModes.length} semantic modes, ${presetIds.length} presets, ${spaces.length} space tokens).',
    );
    return;
  }

  csOutFile.writeAsStringSync(generated);
  stdout.writeln(
    'Generated ${csOutFile.path} (${semanticModes.length} semantic modes, ${presetIds.length} presets, ${spaces.length} space tokens).',
  );
}

String _modeToPresetSlug(String mode) {
  final stripped = mode.replaceFirst(RegExp(r'(Light|Dark)$'), '');
  final kebab = stripped
      .replaceAllMapped(
        RegExp(r'([a-z0-9])([A-Z])'),
        (m) => '${m.group(1)}-${m.group(2)}',
      )
      .toLowerCase();
  return kebab;
}

String _renderCSharp({
  required List<String> semanticModes,
  required List<String> presetIds,
  required List<String> densityModes,
  required Map<String, num> spaces,
  required Map<String, String> fonts,
}) {
  final buf = StringBuffer()
    ..writeln('// <auto-generated>')
    ..writeln(
      '// Generated from IntoChat.figcraft via `dart run tool/sync_tokens.dart`.',
    )
    ..writeln(
      '// Do not edit manually — update variables in IntoChat.figcraft and re-export.',
    )
    ..writeln('// </auto-generated>')
    ..writeln()
    ..writeln('namespace IntoChat.Sdk.UI.Theme;')
    ..writeln()
    ..writeln(
      '/// <summary>Canonical theme presets and semantic modes exported from IntoChat.figcraft.</summary>',
    )
    ..writeln('public static class DesignTokenPresets')
    ..writeln('{');
  for (final id in presetIds) {
    final prop = id
        .split('-')
        .map((p) => p.isEmpty ? p : '${p[0].toUpperCase()}${p.substring(1)}')
        .join();
    buf.writeln('    public const string $prop = "$id";');
  }
  buf
    ..writeln()
    ..writeln(
      '    public static readonly string[] AllPresetIds = [${presetIds.map((p) => '"$p"').join(', ')}];',
    )
    ..writeln(
      '    public static readonly string[] SemanticModes = [${semanticModes.map((m) => '"$m"').join(', ')}];',
    )
    ..writeln('}')
    ..writeln()
    ..writeln(
      '/// <summary>Canonical density modes exported from IntoChat.figcraft.</summary>',
    )
    ..writeln('public static class DesignTokenDensities')
    ..writeln('{')
    ..writeln(
      '    public static readonly string[] AllDensityIds = [${densityModes.map((d) => '"$d"').join(', ')}];',
    )
    ..writeln('}')
    ..writeln()
    ..writeln(
      '/// <summary>Canonical spacing scale exported from IntoChat.figcraft IcFoundation.</summary>',
    )
    ..writeln('public static class DesignTokenSpace')
    ..writeln('{');
  final sortedSpaces = spaces.entries.toList()
    ..sort((a, b) => a.value.compareTo(b.value));
  for (final entry in sortedSpaces) {
    final val = entry.value % 1 == 0
        ? entry.value.toInt().toString()
        : entry.value.toString();
    buf.writeln('    public const double S${entry.key} = $val;');
  }
  buf
    ..writeln('}')
    ..writeln()
    ..writeln(
      '/// <summary>Canonical font voice families exported from IntoChat.figcraft IcTypography.</summary>',
    )
    ..writeln('public static class DesignTokenTypography')
    ..writeln('{');
  final sortedFonts = fonts.entries.toList()
    ..sort((a, b) => a.key.compareTo(b.key));
  for (final entry in sortedFonts) {
    final prop = 'Font${entry.key[0].toUpperCase()}${entry.key.substring(1)}';
    buf.writeln('    public const string $prop = "${entry.value}";');
  }
  buf.writeln('}');
  return buf.toString();
}
