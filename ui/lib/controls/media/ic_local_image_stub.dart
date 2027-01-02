import 'dart:convert';

import 'package:flutter/widgets.dart';

Widget? buildIcUriImage(
  String? uri, {
  BoxFit fit = BoxFit.cover,
  Map<String, String>? headers,
  required Widget Function(BuildContext, Object, StackTrace?) errorBuilder,
}) {
  if (uri == null || uri.isEmpty) return null;
  if (uri.startsWith('data:image/')) {
    final comma = uri.indexOf(',');
    if (comma > 0 && uri.substring(0, comma).contains(';base64')) {
      try {
        final bytes = base64Decode(uri.substring(comma + 1));
        return Image.memory(bytes, fit: fit, errorBuilder: errorBuilder);
      } catch (_) {
        return null;
      }
    }
  }
  if (uri.startsWith('http://') ||
      uri.startsWith('https://') ||
      uri.startsWith('/')) {
    return Image.network(
      uri,
      fit: fit,
      headers: headers != null && headers.isNotEmpty ? headers : null,
      errorBuilder: errorBuilder,
    );
  }
  return null;
}
