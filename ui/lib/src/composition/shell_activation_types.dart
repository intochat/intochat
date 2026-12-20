part of 'shell_activation.dart';

final class AccountActivation extends ShellActivation {
  const AccountActivation();

  @override
  Map<String, dynamic> toWireMap({String? brainId}) => const {
    'kind': 'account',
  };

  @override
  bool operator ==(Object other) => other is AccountActivation;

  @override
  int get hashCode => runtimeType.hashCode;
}

@immutable
final class ReconnectActivation extends ShellActivation {
  const ReconnectActivation({
    this.brainId,
    this.application,
    this.operation,
    this.input,
  });

  final String? brainId;
  final String? application;
  final String? operation;
  final String? input;

  @override
  Map<String, dynamic> toWireMap({String? brainId}) => {
    'kind': 'reconnect',
    if ((brainId ?? this.brainId) case final String b) 'brainId': b,
    if (application != null) 'application': application,
    if (operation != null) 'operation': operation,
    if (input != null) 'input': input,
  };
}

@immutable
final class AppLifecycleActivation extends ShellActivation {
  const AppLifecycleActivation({
    required this.lifecycleKind,
    this.brainId,
    this.name,
    this.request,
    this.consent,
    this.confirmed = false,
    this.target,
    this.extra = const {},
  });

  final AppLifecycleKind lifecycleKind;
  final String? brainId;
  final String? name;
  final Map<String, dynamic>? request;
  final String? consent;
  final bool confirmed;
  final String? target;
  final Map<String, dynamic> extra;

  @override
  Map<String, dynamic> toWireMap({String? brainId}) => {
    ...extra,
    'kind': lifecycleKind.wire,
    if ((brainId ?? this.brainId) case final String b) 'brainId': b,
    if (name != null) 'name': name,
    if (request != null) 'request': request,
    if (consent != null) 'consent': consent,
    if (confirmed) 'confirmed': true,
    if (target != null) 'target': target,
  };
}

@immutable
final class ConnectionsActivation extends ShellActivation {
  const ConnectionsActivation({
    this.brainId,
    this.connectorId,
    this.connectionId,
    this.extra = const {},
  });

  final String? brainId;
  final String? connectorId;
  final String? connectionId;
  final Map<String, dynamic> extra;

  @override
  Map<String, dynamic> toWireMap({String? brainId}) => {
    ...extra,
    'kind': 'connections',
    if ((brainId ?? this.brainId) case final String b) 'brainId': b,
    if (connectorId != null) 'connector': connectorId,
    if (connectionId != null) 'connection': connectionId,
  };
}

@immutable
final class SaveBrainActivation extends ShellActivation {
  const SaveBrainActivation();

  @override
  Map<String, dynamic> toWireMap({String? brainId}) => const {
    'kind': 'save-brain',
  };

  @override
  bool operator ==(Object other) => other is SaveBrainActivation;

  @override
  int get hashCode => runtimeType.hashCode;
}

@immutable
final class SecretVaultActivation extends ShellActivation {
  const SecretVaultActivation({this.brainId, this.name, this.label});

  final String? brainId;
  final String? name;
  final String? label;

  @override
  Map<String, dynamic> toWireMap({String? brainId}) => {
    'kind': 'secret-vault',
    if ((brainId ?? this.brainId) case final String b) 'brainId': b,
    'name': ?name,
    'label': ?label,
  };

  @override
  bool operator ==(Object other) =>
      other is SecretVaultActivation &&
      other.brainId == brainId &&
      other.name == name &&
      other.label == label;

  @override
  int get hashCode => Object.hash(brainId, name, label);
}

@immutable
final class OpenWindowActivation extends ShellActivation {
  const OpenWindowActivation({
    required this.uri,
    this.intent,
    this.brainId,
    this.host = 'window',
  });

  final String uri;
  final String? intent;
  final String? brainId;
  final String host;

  @override
  Map<String, dynamic> toWireMap({String? brainId}) => {
    'kind': 'os_uri',
    'uri': uri,
    'host': host,
    if (intent != null) 'intent': intent,
    if ((brainId ?? this.brainId) case final String b) 'brainId': b,
  };
}

@immutable
final class ShowNeuronActivation extends ShellActivation {
  const ShowNeuronActivation({
    required this.neuron,
    this.brainId,
    this.operation,
    this.input,
    this.argsJson,
    this.rawTransition,
    this.fromNeuron,
    this._hasNavigationPayload,
  });

  final String neuron;
  final String? brainId;
  final String? operation;
  final String? input;
  final String? argsJson;
  final String? rawTransition;
  final String? fromNeuron;
  final bool? _hasNavigationPayload;

  bool get hasNavigationPayload =>
      _hasNavigationPayload ??
      (_nonEmptyString(input) != null ||
          _nonEmptyString(argsJson) != null ||
          _nonEmptyString(rawTransition) != null);

  @override
  Map<String, dynamic> toWireMap({String? brainId}) => {
    if ((brainId ?? this.brainId) case final String b) 'brainId': b,
    'neuron': neuron,
    if (operation != null) 'operation': operation,
    if (input != null) 'input': input,
    if (argsJson != null) 'argsJson': argsJson,
    if (rawTransition != null) 'transition': rawTransition,
    if (fromNeuron != null) 'fromNeuron': fromNeuron,
  };
}

@immutable
final class WorkspaceAppActivation extends ShellActivation {
  const WorkspaceAppActivation({
    required this.application,
    this.brainId,
    this.neuron,
    this.operation = 'open',
    this.input,
    this.argsJson,
    this.rawTransition,
    this.fromNeuron,
    this.settingsSection,
    this._hasNavigationPayload,
    this.extra = const {},
    this.includeWireKind = true,
  });

  factory WorkspaceAppActivation.settings({
    String? brainId,
    String tab = '',
    String? section,
  }) => WorkspaceAppActivation(
    application: 'settings',
    brainId: brainId,
    operation: 'open',
    input: tab,
    settingsSection: section,
    hasNavigationPayload: false,
  );

  factory WorkspaceAppActivation.configuration({
    String? brainId,
    required String application,
  }) => WorkspaceAppActivation(
    application: 'apps',
    brainId: brainId,
    operation: 'open',
    input: 'installed:$application',
    hasNavigationPayload: true,
  );

  final String application;
  final String? brainId;
  final String? neuron;
  final String? operation;
  final String? input;
  final String? argsJson;
  final String? rawTransition;
  final String? fromNeuron;
  final String? settingsSection;
  final bool? _hasNavigationPayload;

  bool get hasNavigationPayload =>
      _hasNavigationPayload ??
      (nonEmptyInput != null ||
          _nonEmptyString(argsJson) != null ||
          _nonEmptyString(rawTransition) != null);

  final Map<String, dynamic> extra;
  final bool includeWireKind;

  String? get nonEmptyInput => _nonEmptyString(input);

  @override
  Map<String, dynamic> toWireMap({String? brainId}) => {
    ...extra,
    if (includeWireKind) 'kind': 'workspace',
    if ((brainId ?? this.brainId) case final String b) 'brainId': b,
    'application': application,
    if (neuron != null) 'neuron': neuron,
    if (operation != null) 'operation': operation,
    if (input != null) 'input': input,
    if (argsJson != null) 'argsJson': argsJson,
    if (rawTransition != null) 'transition': rawTransition,
    if (fromNeuron != null) 'fromNeuron': fromNeuron,
  };
}
