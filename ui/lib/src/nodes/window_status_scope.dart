import 'package:flutter/widgets.dart';

/// What an app's view asks its hosting window to show in the title bar: a
/// status dot (`ok`, `working`, `error`, or empty for none), the dot's hover
/// text, and an address the window's menu offers as "Open in browser".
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

/// Lets a view inside a desktop window report [WindowAppStatus] to the
/// window. A view outside any window finds no scope and reports nothing.
class WindowStatusScope extends InheritedWidget {
  const WindowStatusScope({
    super.key,
    required this.onStatus,
    required super.child,
  });

  final ValueChanged<WindowAppStatus> onStatus;

  static WindowStatusScope? maybeOf(BuildContext context) =>
      context.getInheritedWidgetOfExactType<WindowStatusScope>();

  /// Reports [status] after this frame, so a build never mutates its window.
  static void report(BuildContext context, WindowAppStatus status) {
    final scope = maybeOf(context);
    if (scope == null) return;
    WidgetsBinding.instance.addPostFrameCallback((_) => scope.onStatus(status));
  }

  @override
  bool updateShouldNotify(WindowStatusScope oldWidget) => false;
}
