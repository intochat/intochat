import 'package:flutter/widgets.dart';

@immutable
final class IcMediaScope extends InheritedWidget {
  const IcMediaScope({
    super.key,
    required this.resolveUri,
    required this.headers,
    required super.child,
  });

  final String Function(String uri) resolveUri;
  final Map<String, String> Function() headers;

  static IcMediaScope? maybeOf(BuildContext context) =>
      context.dependOnInheritedWidgetOfExactType<IcMediaScope>();

  @override
  bool updateShouldNotify(covariant IcMediaScope oldWidget) =>
      resolveUri != oldWidget.resolveUri || headers != oldWidget.headers;
}
