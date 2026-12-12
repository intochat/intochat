import 'dart:typed_data';

import 'package:file_picker/file_picker.dart';

import 'picked_file_bytes_io.dart'
    if (dart.library.js_interop) 'picked_file_bytes_web.dart'
    as file_bytes;

/// Resolves bytes for a [PlatformFile], falling back to streaming from [PlatformFile.path]
/// on desktop/mobile when `FilePicker` omits in-memory bytes for large files.
Future<Uint8List?> resolvePickedFileBytes(PlatformFile picked) async {
  if (picked.bytes != null) return picked.bytes;
  return file_bytes.readLocalFileBytes(picked.path);
}
