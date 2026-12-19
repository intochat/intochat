import '../../generated/node_models.dart';
import 'workspace_models.dart';


sealed class UiAction {
  const UiAction();

  String get kind;

  Map<String, Object?> toJson();

  Map<String, Object?> toRequestJson();

  static UiAction fromJson(Map<String, dynamic> json) => switch (json['kind']) {
    'act' => ActAction.fromJson(json),
    'confirmation' => ConfirmationAction.fromJson(json),
    'webbrowser' => WebBrowserAction.fromJson(json),
    final other => throw ArgumentError.value(other, 'kind', 'Unknown UI event'),
  };
}

final class ActAction extends UiAction {
  const ActAction({
    required this.neuron,
    required this.target,
    required this.signal,
    this.args,
    this.value,
  });

  final String neuron;
  final String target;
  final String signal;
  final Object? args;
  final String? value;

  @override
  String get kind => 'act';

  factory ActAction.fromJson(Map<String, dynamic> json) {
    final neuron = json['neuron'];
    final target = json['target'];
    final signal = json['signal'];
    if (neuron is! String || target is! String || signal is! String) {
      throw ArgumentError(
        'ActAction requires string neuron, target, and signal.',
      );
    }
    return ActAction(
      neuron: neuron,
      target: target,
      signal: signal,
      args: json['args'],
      value: json['value'] as String?,
    );
  }

  @override
  Map<String, Object?> toRequestJson() => {
    'neuron': neuron,
    'target': target,
    'signal': signal,
    'args': args,
    'value': ?value,
  };

  @override
  Map<String, Object?> toJson() => {'kind': kind, ...toRequestJson()};

  @override
  String toString() =>
      'ActAction(neuron: $neuron, target: $target, signal: $signal, args: $args, value: $value)';
}

final class ConfirmationAction extends UiAction {
  const ConfirmationAction({required this.planId, required this.approve});

  final String planId;
  final bool approve;

  @override
  String get kind => 'confirmation';

  factory ConfirmationAction.fromJson(Map<String, dynamic> json) {
    final planId = json['planId'];
    final approve = json['approve'];
    if (planId is! String || approve is! bool) {
      throw ArgumentError(
        'ConfirmationAction requires string planId and bool approve.',
      );
    }
    return ConfirmationAction(planId: planId, approve: approve);
  }

  @override
  Map<String, Object?> toRequestJson() => {'approve': approve};

  @override
  Map<String, Object?> toJson() => {
    'kind': kind,
    'planId': planId,
    'approve': approve,
  };

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is ConfirmationAction &&
          other.planId == planId &&
          other.approve == approve;

  @override
  int get hashCode => Object.hash(planId, approve);

  @override
  String toString() => 'ConfirmationAction(planId: $planId, approve: $approve)';
}

sealed class WebBrowserAction extends UiAction {
  const WebBrowserAction({required this.name});

  final String name;

  String get action;

  @override
  String get kind => 'webbrowser';

  static WebBrowserAction fromJson(Map<String, dynamic> json) {
    final name = json['name'];
    if (name is! String) {
      throw ArgumentError.value(name, 'name', 'Browser action requires name.');
    }
    return switch (json['action']) {
      'connect' => WebBrowserConnectAction(
        name: name,
        port: (json['port'] as num).toInt(),
        sessionId: json['sessionId'] as String,
      ),
      'disconnect' => WebBrowserDisconnectAction(
        name: name,
        sessionId: json['sessionId'] as String,
      ),
      'unavailable' => WebBrowserUnavailableAction(
        name: name,
        reason: json['reason'] as String,
      ),
      final other => throw ArgumentError.value(
        other,
        'action',
        'Unknown browser action.',
      ),
    };
  }
}

final class WebBrowserConnectAction extends WebBrowserAction {
  const WebBrowserConnectAction({
    required super.name,
    required this.port,
    required this.sessionId,
  });

  final int port;
  final String sessionId;

  @override
  String get action => 'connect';

  @override
  Map<String, Object?> toRequestJson() => {
    'name': name,
    'port': port,
    'sessionId': sessionId,
  };

  @override
  Map<String, Object?> toJson() => {
    'kind': kind,
    'action': action,
    ...toRequestJson(),
  };

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is WebBrowserConnectAction &&
          other.name == name &&
          other.port == port &&
          other.sessionId == sessionId;

  @override
  int get hashCode => Object.hash(name, port, sessionId);
}

final class WebBrowserDisconnectAction extends WebBrowserAction {
  const WebBrowserDisconnectAction({
    required super.name,
    required this.sessionId,
  });

  final String sessionId;

  @override
  String get action => 'disconnect';

  @override
  Map<String, Object?> toRequestJson() => {
    'name': name,
    'sessionId': sessionId,
  };

  @override
  Map<String, Object?> toJson() => {
    'kind': kind,
    'action': action,
    ...toRequestJson(),
  };

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is WebBrowserDisconnectAction &&
          other.name == name &&
          other.sessionId == sessionId;

  @override
  int get hashCode => Object.hash(name, sessionId);
}

final class WebBrowserUnavailableAction extends WebBrowserAction {
  const WebBrowserUnavailableAction({
    required super.name,
    required this.reason,
  });

  final String reason;

  @override
  String get action => 'unavailable';

  @override
  Map<String, Object?> toRequestJson() => {'name': name, 'reason': reason};

  @override
  Map<String, Object?> toJson() => {
    'kind': kind,
    'action': action,
    ...toRequestJson(),
  };

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is WebBrowserUnavailableAction &&
          other.name == name &&
          other.reason == reason;

  @override
  int get hashCode => Object.hash(name, reason);
}


final class UiViewRef {
  const UiViewRef({required this.kind, required this.name});

  final String kind;
  final String name;

  factory UiViewRef.fromJson(Map<String, dynamic> json) => UiViewRef(
    kind: (json['kind'] as String?) ?? '',
    name: (json['name'] as String?) ?? '',
  );

  Map<String, Object?> toJson() => {'kind': kind, 'name': name};

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is UiViewRef && other.kind == kind && other.name == name;

  @override
  int get hashCode => Object.hash(kind, name);

  @override
  String toString() => 'UiViewRef(kind: $kind, name: $name)';
}

sealed class UiNodePayload {
  const UiNodePayload();

  static UiNodePayload fromJson(String kind, Map<String, dynamic> json) =>
      switch (kind) {
        'view' ||
        'child' ||
        'confirmation' ||
        'screen' => PublishedViewPayload.fromJson(json),
        'viewport' => ViewportPayload.fromJson(json),
        'webbrowser' => WebBrowserPayload.fromJson(json),
        'connect' => ConnectPayload.fromJson(json),
        'error' => ErrorPayload.fromJson(json),
        _ => ErrorPayload(error: 'Unknown node kind: $kind'),
      };

  static UiNodePayload fromDynamic(String kind, Object? raw) {
    if (raw == null) {
      return switch (kind) {
        'view' ||
        'child' ||
        'confirmation' ||
        'screen' => const PublishedViewPayload(),
        'viewport' => const ViewportPayload(),
        'webbrowser' => const WebBrowserPayload(),
        'connect' => const ConnectPayload(),
        _ => ErrorPayload(error: 'Empty payload for kind: $kind'),
      };
    }
    if (raw is Map) {
      return fromJson(kind, Map<String, dynamic>.from(raw));
    }
    throw FormatException(
      'Expected JSON object for node kind "$kind", got ${raw.runtimeType}.',
    );
  }
}

final class PublishedViewPayload extends UiNodePayload {
  const PublishedViewPayload({
    this.alias,
    this.generation = 0,
    this.view,
    this.acts,
  });

  final String? alias;
  final int generation;
  final AppView? view;

  final String? acts;

  bool get isScreenView => acts == 'act';
  bool get hasView => view != null;

  factory PublishedViewPayload.fromJson(Map<String, dynamic> json) {
    final rawView = json['view'] is Map
        ? Map<String, dynamic>.from(json['view'] as Map)
        : json;
    final view = rawView['root'] is Map ? AppView.fromJson(rawView) : null;
    return PublishedViewPayload(
      alias: json['alias'] is String ? json['alias'] as String : null,
      generation: json['generation'] is num
          ? (json['generation'] as num).toInt()
          : 0,
      view: view,
      acts: rawView['acts'] is String ? rawView['acts'] as String : null,
    );
  }
}

final class ViewportPayload extends UiNodePayload {
  const ViewportPayload({
    this.generation,
    this.revision,
    this.target,
    this.root,
    this.error,
  });

  final int? generation;

  final int? revision;

  final WorkspaceViewReference? target;

  final UiViewRef? root;

  final String? error;

  factory ViewportPayload.fromJson(Map<String, dynamic> json) {
    final rawRoot = json['root'];
    final root =
        rawRoot is Map && rawRoot['kind'] is String && rawRoot['name'] is String
        ? UiViewRef.fromJson(Map<String, dynamic>.from(rawRoot))
        : null;
    final rawTarget = json['target'];
    final target = rawTarget is Map
        ? WorkspaceViewReference.fromJson(Map<String, dynamic>.from(rawTarget))
        : null;
    return ViewportPayload(
      generation: json['generation'] is num
          ? (json['generation'] as num).toInt()
          : null,
      revision: json['revision'] is num
          ? (json['revision'] as num).toInt()
          : null,
      target: target,
      root: root,
      error: json['error'] is String ? json['error'] as String : null,
    );
  }

  Map<String, Object?> toJson() => {
    'generation': ?generation,
    'revision': ?revision,
    'target': ?target?.toJson(),
    'root': ?root?.toJson(),
    'error': ?error,
  };
}

final class WebBrowserPayload extends UiNodePayload {
  const WebBrowserPayload({
    this.name = '',
    this.version = 0,
    this.uri = '',
    this.title = '',
    this.connection = '',
    this.error = '',
    this.actualUrl = '',
  });

  final String name;
  final int version;
  final String uri;
  final String title;
  final String connection;
  final String error;
  final String actualUrl;

  factory WebBrowserPayload.fromJson(Map<String, dynamic> json) {
    final definition = json['definition'] is Map
        ? Map<String, dynamic>.from(json['definition'] as Map)
        : json;
    return WebBrowserPayload(
      name: (definition['name'] as String?) ?? (json['name'] as String?) ?? '',
      version: json['version'] is num ? (json['version'] as num).toInt() : 0,
      uri: (definition['uri'] as String?) ?? '',
      title:
          (definition['title'] as String?) ?? (json['title'] as String?) ?? '',
      connection: json['connection'] is String
          ? json['connection'] as String
          : '',
      error: json['error'] is String ? json['error'] as String : '',
      actualUrl: json['actualUrl'] is String ? json['actualUrl'] as String : '',
    );
  }

  Map<String, Object?> toJson() => {
    'name': name,
    'version': version,
    'uri': uri,
    'title': title,
    'connection': connection,
    'error': error,
    'actualUrl': actualUrl,
  };
}

final class ConnectPayload extends UiNodePayload {
  const ConnectPayload({this.root, this.activationApp});

  final UiViewRef? root;
  final String? activationApp;

  factory ConnectPayload.fromJson(Map<String, dynamic> json) {
    final rawRoot = json['root'];
    final root =
        rawRoot is Map && rawRoot['kind'] is String && rawRoot['name'] is String
        ? UiViewRef.fromJson(Map<String, dynamic>.from(rawRoot))
        : null;
    return ConnectPayload(
      root: root,
      activationApp: json['activationApp'] is String
          ? json['activationApp'] as String
          : null,
    );
  }

  Map<String, Object?> toJson() => {
    'root': root?.toJson(),
    'activationApp': activationApp,
  };
}

final class ErrorPayload extends UiNodePayload {
  const ErrorPayload({required this.error, this.reason});

  final String error;
  final String? reason;

  factory ErrorPayload.fromJson(Map<String, dynamic> json) => ErrorPayload(
    error: (json['error'] as String?) ?? '',
    reason: json['reason'] is String ? json['reason'] as String : null,
  );

  Map<String, Object?> toJson() => {'error': error, 'reason': ?reason};
}
