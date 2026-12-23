import 'dart:io';

Future<String> ensureSovereignVoiceTempDir(String baseRuntimeDir) async {
  final dir = Directory('$baseRuntimeDir${Platform.pathSeparator}voice-tmp');
  if (!await dir.exists()) {
    await dir.create(recursive: true);
  }
  return dir.path;
}

Future<List<int>> readVoiceBytes(String path) => File(path).readAsBytes();

String joinVoicePath(String directory, String fileName) =>
    '$directory${Platform.pathSeparator}$fileName';

Future<void> deleteVoiceFile(String path) async {
  for (var attempt = 0; ; attempt++) {
    try {
      await File(path).delete();
      return;
    } on PathNotFoundException {
      return;
    } on FileSystemException catch (error) {
      if (!Platform.isWindows || ![5, 32].contains(error.osError?.errorCode)) {
        rethrow;
      }
      final type = await FileSystemEntity.type(path, followLinks: false);
      if (type == FileSystemEntityType.notFound) return;
      if (type != FileSystemEntityType.file || attempt >= 3) rethrow;
      await Future<void>.delayed(Duration(milliseconds: 20 * (1 << attempt)));
    }
  }
}
