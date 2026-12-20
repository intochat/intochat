import '../../generated/node_models.dart';
import 'workspace_models.dart';

part 'ui_wire_payload_models.dart';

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


