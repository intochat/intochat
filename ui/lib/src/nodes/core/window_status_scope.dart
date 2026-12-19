import 'package:flutter/widgets.dart';

@immutable
final class WindowAppStatus {
  const WindowAppStatus({
    this.status = '',
    this.label = '',
    this.externalUrl = '',
  });

  static const none = WindowAppStatus();

  final String status;
  final String label;
  final String externalUrl;

  bool get isEmpty => status.isEmpty && externalUrl.isEmpty;

  @override
  bool operator ==(Object other) =>
      other is WindowAppStatus &&
      other.status == status &&
      other.label == label &&
      other.externalUrl == externalUrl;

  @override
  int get hashCode => Object.hash(status, label, externalUrl);
}

class WindowStatusScope extends InheritedWidget {
  const WindowStatusScope({
    super.key,
    required this.onStatus,
    required super.child,
  });

  final ValueChanged<WindowAppStatus> onStatus;

  static WindowStatusScope? maybeOf(BuildContext context) =>
      context.getInheritedWidgetOfExactType<WindowStatusScope>();

  static void report(BuildContext context, WindowAppStatus status) {
    final scope = maybeOf(context);
    if (scope == null) return;
    WidgetsBinding.instance.addPostFrameCallback((_) => scope.onStatus(status));
  }

  @override
  bool updateShouldNotify(WindowStatusScope oldWidget) => false;
}
