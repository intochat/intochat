import 'dart:io';

import 'package:analyzer/dart/analysis/features.dart';
import 'package:analyzer/dart/analysis/utilities.dart';
import 'package:analyzer/dart/ast/ast.dart';
import 'package:yaml/yaml.dart';

const int _maxLibLines = 620;

const Set<String> _themeForbiddenLayers = <String>{
  'controls',
  'wire',
  'runtime',
  'shell',
  'features',
};

const Set<String> _controlsForbiddenLayers = <String>{
  'wire',
  'runtime',
  'shell',
  'features',
};

List<String> checkDartSourcePurity(String relativePath, String source) {
  final norm = relativePath.replaceAll('\\', '/');
  final violations = <String>[];

  final parsed = parseString(
    content: source,
    path: norm,
    featureSet: FeatureSet.latestLanguageVersion(),
    throwIfDiagnostics: false,
  );
  final unit = parsed.unit;

  for (final directive in unit.directives) {
    if (directive is PartOfDirective && norm.startsWith('lib/')) {
      violations.add('$norm uses forbidden part-of shredding');
      continue;
    }

    if (directive is NamespaceDirective) {
      final uri = directive.uri.stringValue;
      if (uri != null) {
        _checkUri(norm, uri, violations);
      }

      for (final configuration in directive.configurations) {
        final condUri = configuration.uri.stringValue;
        if (condUri != null) {
          _checkUri(norm, condUri, violations);
        }
      }
    }
  }

  final lineCount = source.split('\n').length;
  if (norm.startsWith('lib/') && lineCount > _maxLibLines) {
    violations.add('$norm exceeds $_maxLibLines LOC ($lineCount)');
  }
  if (norm.startsWith('lib/') &&
      (norm.contains('_v5_') || norm.contains('_v8_'))) {
    violations.add('$norm uses forbidden historical v5/v8 slice naming');
  }

  return violations;
}

void _checkUri(String norm, String uri, List<String> violations) {
  if (uri == 'package:flutter/material.dart') {
    violations.add('$norm imports Material');
  } else if (uri == 'package:flutter/cupertino.dart') {
    violations.add('$norm imports Cupertino');
  } else if (uri.startsWith('package:mix/')) {
    violations.add('$norm imports Mix');
  }

  if (norm.startsWith('lib/theme/') &&
      _targetsForbiddenLayer(uri, _themeForbiddenLayers)) {
    violations.add('$norm (theme) illegally imports $uri');
  }
  if (norm.startsWith('lib/controls/') &&
      _targetsForbiddenLayer(uri, _controlsForbiddenLayers)) {
    violations.add('$norm (controls) illegally imports $uri');
  }
}

bool _targetsForbiddenLayer(String uri, Set<String> forbiddenLayers) {
  if (uri.startsWith('dart:')) {
    return false;
  }

  final String pathPart;
  if (uri.startsWith('package:intochat_os_flutter_shell/')) {
    pathPart = uri.substring('package:intochat_os_flutter_shell/'.length);
  } else if (uri.startsWith('package:')) {
    return false;
  } else {
    pathPart = uri;
  }

  final segments = pathPart.split('/');
  for (final segment in segments) {
    if (forbiddenLayers.contains(segment)) {
      return true;
    }
  }
  return false;
}

List<String> checkPubspecPurity(String pubspecContent) {
  final violations = <String>[];
  final doc = loadYaml(pubspecContent);
  if (doc is! YamlMap) {
    return <String>['pubspec.yaml did not parse as a YAML mapping'];
  }

  final flutter = doc['flutter'];
  if (flutter is! YamlMap || flutter['uses-material-design'] != false) {
    violations.add('pubspec.yaml must set flutter.uses-material-design: false');
  }

  final dependencies = doc['dependencies'];
  if (dependencies is YamlMap) {
    if (dependencies.containsKey('mix')) {
      violations.add('pubspec.yaml must not depend on mix');
    }
    if (dependencies.containsKey('gpt_markdown')) {
      violations.add('pubspec.yaml must not depend on gpt_markdown');
    }
  }

  return violations;
}

List<String> checkConditionalFfiBridge(Directory uiRoot) {
  final violations = <String>[];
  const bridgeRel = 'lib/runtime/transport/intochat_net_bridge.dart';
  final bridgeFile = File('${uiRoot.path}/$bridgeRel');
  if (!bridgeFile.existsSync()) {
    return <String>['Missing conditional FFI bridge entrypoint: $bridgeRel'];
  }

  final parsed = parseString(
    content: bridgeFile.readAsStringSync(),
    path: bridgeRel,
    featureSet: FeatureSet.latestLanguageVersion(),
    throwIfDiagnostics: false,
  );

  ExportDirective? bridgeExport;
  for (final directive in parsed.unit.directives) {
    if (directive is ExportDirective &&
        directive.uri.stringValue == 'intochat_net_bridge_stub.dart') {
      bridgeExport = directive;
      break;
    }
  }

  if (bridgeExport == null) {
    violations.add(
      '$bridgeRel must export intochat_net_bridge_stub.dart as default target',
    );
    return violations;
  }

  final hasFfiConfig = bridgeExport.configurations.any(
    (config) =>
        config.name.toSource() == 'dart.library.ffi' &&
        config.uri.stringValue == 'intochat_net_bridge_ffi.dart',
  );
  if (!hasFfiConfig) {
    violations.add(
      '$bridgeRel must conditionally export intochat_net_bridge_ffi.dart when dart.library.ffi is available',
    );
  }

  final stubFile = File(
    '${uiRoot.path}/lib/runtime/transport/intochat_net_bridge_stub.dart',
  );
  final ffiFile = File(
    '${uiRoot.path}/lib/runtime/transport/intochat_net_bridge_ffi.dart',
  );
  if (!stubFile.existsSync()) {
    violations.add('Missing conditional FFI bridge stub: ${stubFile.path}');
  }
  if (!ffiFile.existsSync()) {
    violations.add('Missing conditional FFI bridge FFI impl: ${ffiFile.path}');
  }

  return violations;
}

List<String> verifyUiPurity(Directory uiRoot) {
  final violations = <String>[];
  final pubspecFile = File('${uiRoot.path}/pubspec.yaml');
  violations.addAll(checkPubspecPurity(pubspecFile.readAsStringSync()));
  violations.addAll(checkConditionalFfiBridge(uiRoot));

  for (final subDirName in const <String>['lib', 'test']) {
    final root = Directory('${uiRoot.path}/$subDirName');
    if (!root.existsSync()) {
      continue;
    }

    for (final entity in root.listSync(recursive: true)) {
      if (entity is! File || !entity.path.endsWith('.dart')) {
        continue;
      }

      final fullNorm = entity.path.replaceAll('\\', '/');
      final rootNorm = uiRoot.path.replaceAll('\\', '/');
      final rel = fullNorm.startsWith('$rootNorm/')
          ? fullNorm.substring(rootNorm.length + 1)
          : fullNorm;

      if (rel.contains('/wire/generated/') || rel.endsWith('.g.dart')) {
        continue;
      }

      violations.addAll(checkDartSourcePurity(rel, entity.readAsStringSync()));
    }
  }

  return violations;
}

void main() {
  final violations = verifyUiPurity(Directory.current);
  if (violations.isNotEmpty) {
    stderr.writeln('Sovereign UI purity check failed:');
    for (final v in violations) {
      stderr.writeln('  - $v');
    }
    exitCode = 1;
    return;
  }

  stdout.writeln('Sovereign UI purity AST check passed.');
}
