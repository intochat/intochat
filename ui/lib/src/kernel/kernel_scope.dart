import 'package:flutter/widgets.dart';

import '../core/neuron_channel.dart';
import '../core/ui_client.dart';
import 'kernel_config.dart';
import 'kernel_session.dart';

final class KernelScope extends InheritedWidget {
  const KernelScope({
    super.key,
    required this.config,
    required this.link,
    required this.client,
    required this.session,
    required super.child,
  });

  final KernelConfig config;
  final NeuronLink link;
  final IntoChatOSUiClient client;
  final ValueNotifier<KernelSession> session;

  static KernelScope of(BuildContext context) {
    final scope = context.dependOnInheritedWidgetOfExactType<KernelScope>();
    assert(scope != null, 'No KernelScope found in widget tree.');
    return scope!;
  }

  static KernelScope? maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<KernelScope>();

  @override
  bool updateShouldNotify(KernelScope oldWidget) =>
      config != oldWidget.config ||
      link != oldWidget.link ||
      client != oldWidget.client ||
      session != oldWidget.session;
}
