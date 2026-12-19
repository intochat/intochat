import 'dart:io';
import 'dart:typed_data';

Future<Uint8List?> readLocalFileBytes(String? path) async {
  if (path == null || path.isEmpty) return null;
  return File(path).readAsBytes();
}
