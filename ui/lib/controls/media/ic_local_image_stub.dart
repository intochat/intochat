import 'package:flutter/widgets.dart';

Widget? buildIcUriImage(
  String? uri, {
  BoxFit fit = BoxFit.cover,
  required Widget Function(BuildContext, Object, StackTrace?) errorBuilder,
}) {
  if (uri == null || uri.isEmpty) return null;
  if (uri.startsWith('http://') || uri.startsWith('https://')) {
    return Image.network(uri, fit: fit, errorBuilder: errorBuilder);
  }
  return null;
}
