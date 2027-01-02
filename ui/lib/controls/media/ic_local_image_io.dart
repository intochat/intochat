import 'dart:convert';
import 'dart:io';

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
  if (uri.startsWith('http://') || uri.startsWith('https://')) {
    return Image.network(
      uri,
      fit: fit,
      headers: headers != null && headers.isNotEmpty ? headers : null,
      errorBuilder: errorBuilder,
    );
  }
  String? localPath;
  if (uri.startsWith('file://')) {
    localPath = Uri.tryParse(uri)?.toFilePath();
  } else if (uri.startsWith('/') ||
      (uri.length > 2 && uri[1] == ':' && (uri[2] == '\\' || uri[2] == '/'))) {
    localPath = uri;
  }
  if (localPath != null && localPath.isNotEmpty) {
    final file = File(localPath);
    if (file.existsSync()) {
      return Image.file(file, fit: fit, errorBuilder: errorBuilder);
    }
  }
  return null;
}
