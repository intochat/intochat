part of 'ui_wire_models.dart';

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
