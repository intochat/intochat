import 'package:flutter/widgets.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';

import '../node_context.dart';
import 'node_renderer.dart';

final class BrainViewScope extends InheritedWidget {
  const BrainViewScope({
    super.key,
    required this.nodeContext,
    required super.child,
  });

  final NodeContext nodeContext;

  static NodeContext of(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<BrainViewScope>()!.nodeContext;

  static NodeContext? maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<BrainViewScope>()?.nodeContext;

  @override
  bool updateShouldNotify(BrainViewScope oldWidget) =>
      nodeContext != oldWidget.nodeContext;
}

final class NodeWidget extends StatelessWidget {
  const NodeWidget(this.node, {super.key, this.contextOverride});

  final Node node;
  final NodeContext? contextOverride;

  @override
  Widget build(BuildContext context) {
    final ctx = contextOverride ?? BrainViewScope.of(context);
    return NodeRenderer.render(node, ctx);
  }
}
