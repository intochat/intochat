import 'package:flutter/foundation.dart';

part 'shell_activation_types.dart';
enum AppLifecycleKind {
  install('install'),
  update('update'),
  remove('remove');

  const AppLifecycleKind(this.wire);
  final String wire;

  static AppLifecycleKind? tryParse(Object? raw) => switch (raw) {
    'install' => AppLifecycleKind.install,
    'update' => AppLifecycleKind.update,
    'remove' => AppLifecycleKind.remove,
    _ => null,
  };
}

String? _nonEmptyString(Object? value) {
  if (value is! String) return null;
  return value.trim().isEmpty ? null : value;
}

@immutable
sealed class ShellActivation {
  const ShellActivation();

  static ShellActivation? tryFromWireMap(Map<String, dynamic> raw) {
    final kind = raw['kind'];
    final brainId = _nonEmptyString(raw['brainId']);

    if (kind == 'account') {
      return const AccountActivation();
    }
    if (kind == 'save-brain') {
      return const SaveBrainActivation();
    }
    if (kind == 'secret-vault') {
      return SecretVaultActivation(
        brainId: brainId,
        name: _nonEmptyString(raw['name']),
        label: _nonEmptyString(raw['label']),
      );
    }
    if (kind == 'reconnect') {
      return ReconnectActivation(
        brainId: brainId,
        application: _nonEmptyString(raw['application']),
        operation: _nonEmptyString(raw['operation']),
        input: raw['input'] is String ? raw['input'] as String : null,
      );
    }
    if (AppLifecycleKind.tryParse(kind) case final lifecycleKind?) {
      final extra = <String, dynamic>{
        for (final entry in raw.entries)
          if (const {
                'kind',
                'brainId',
                'name',
                'request',
                'consent',
                'confirmed',
                'target',
              }.contains(entry.key) ==
              false)
            entry.key: entry.value,
      };
      return AppLifecycleActivation(
        lifecycleKind: lifecycleKind,
        brainId: brainId,
        name: raw['name'] is String ? raw['name'] as String : null,
        request: raw['request'] is Map
            ? Map<String, dynamic>.from(raw['request'] as Map)
            : null,
        consent: raw['consent'] is String ? raw['consent'] as String : null,
        confirmed: raw['confirmed'] == true,
        target: raw['target'] is String ? raw['target'] as String : null,
        extra: extra,
      );
    }
    if (kind == 'connections') {
      final extra = <String, dynamic>{
        for (final entry in raw.entries)
          if (entry.key != 'kind' &&
              entry.key != 'brainId' &&
              entry.key != 'connector' &&
              entry.key != 'connection')
            entry.key: entry.value,
      };
      return ConnectionsActivation(
        brainId: brainId,
        connectorId: raw['connector'] is String
            ? raw['connector'] as String
            : null,
        connectionId: raw['connection'] is String
            ? raw['connection'] as String
            : null,
        extra: extra,
      );
    }
    if (kind == 'os_uri') {
      final uri = '${raw['uri'] ?? ''}';
      return OpenWindowActivation(
        uri: uri,
        intent: raw['intent'] is String ? raw['intent'] as String : null,
        brainId: brainId,
        host: raw['host'] is String ? raw['host'] as String : 'window',
      );
    }
    if (kind == 'settings') {
      final tab = raw['tab'] is String ? raw['tab'] as String : '';
      return WorkspaceAppActivation.settings(brainId: brainId, tab: tab);
    }
    if (raw['view'] == 'configuration' && raw['application'] is String) {
      return WorkspaceAppActivation.configuration(
        brainId: brainId,
        application: raw['application'] as String,
      );
    }

    final application = _nonEmptyString(raw['application']);
    final neuron = _nonEmptyString(raw['neuron']);
    final operation = _nonEmptyString(raw['operation']);
    final rawInput = raw['input'] is String ? raw['input'] as String : null;
    final nonEmptyInput = _nonEmptyString(rawInput);
    final argsJson = _nonEmptyString(raw['argsJson'] ?? raw['args']);
    final rawTransition = _nonEmptyString(raw['transition']);
    final fromNeuron = _nonEmptyString(raw['fromNeuron']);
    final hasNavPayload = raw['hasNavigationPayload'] is bool
        ? raw['hasNavigationPayload'] as bool
        : (nonEmptyInput != null || argsJson != null || rawTransition != null);

    if (application != null) {
      final extra = <String, dynamic>{
        for (final entry in raw.entries)
          if (!const {
            'kind',
            'brainId',
            'application',
            'neuron',
            'operation',
            'input',
            'argsJson',
            'args',
            'transition',
            'fromNeuron',
            'hasNavigationPayload',
          }.contains(entry.key))
            entry.key: entry.value,
      };
      return WorkspaceAppActivation(
        application: application,
        brainId: brainId,
        neuron: neuron,
        operation: operation,
        input: rawInput,
        argsJson: argsJson,
        rawTransition: rawTransition,
        fromNeuron: fromNeuron,
        hasNavigationPayload: hasNavPayload,
        extra: extra,
        includeWireKind: kind == 'workspace',
      );
    }

    if (neuron != null) {
      return ShowNeuronActivation(
        neuron: neuron,
        brainId: brainId,
        operation: operation,
        input: rawInput,
        argsJson: argsJson,
        rawTransition: rawTransition,
        fromNeuron: fromNeuron,
        hasNavigationPayload: hasNavPayload,
      );
    }

    return null;
  }

  static ShellActivation fromWireMap(Map<String, dynamic> raw) {
    final parsed = tryFromWireMap(raw);
    if (parsed == null) {
      throw FormatException('Unsupported shell activation wire map: $raw');
    }
    return parsed;
  }

  Map<String, dynamic> toWireMap({String? brainId});
}

@immutable
