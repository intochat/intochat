import 'dart:io';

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
