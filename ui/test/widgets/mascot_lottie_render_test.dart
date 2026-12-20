import 'dart:io';
import 'dart:typed_data';
import 'dart:ui' as ui;

// ignore: depend_on_referenced_packages
import 'package:archive/archive.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/primitives/feedback/ui_lottie.dart';
import 'package:lottie/lottie.dart';

Future<int> _countVisiblePixels(String path) async {
  final bytes = File(path).readAsBytesSync();
  final archive = ZipDecoder().decodeBytes(bytes);
  final animFile = archive.files.firstWhere(
    (f) => f.name.startsWith('animations/') && f.name.endsWith('.json'),
  );
  final normalized = UiLottie.normalizeLottieBytes(
    Uint8List.fromList(animFile.content as List<int>),
  );
  final comp = await LottieComposition.fromBytes(normalized);
  if (comp.warnings.isNotEmpty) {
    // ignore: avoid_print
    print('$path WARNINGS: ${comp.warnings}');
  }
  final recorder = ui.PictureRecorder();
  final canvas = ui.Canvas(recorder);
  final drawable = LottieDrawable(comp)..setProgress(0.05);
  drawable.draw(canvas, const ui.Rect.fromLTWH(0, 0, 88, 88));
  final picture = recorder.endRecording();
  final img = await picture.toImage(88, 88);
  final bd = await img.toByteData(format: ui.ImageByteFormat.rawRgba);
  final rgba = bd!.buffer.asUint8List();
  var visible = 0;
  for (var i = 3; i < rgba.length; i += 4) {
    if (rgba[i] > 20) visible++;
  }
  return visible;
}

void main() {
  test('all 10 mascots render visible pixels at 88x88', () async {
    final results = <String, int>{};
    for (final m in [
      'ino',
      'sizzy',
      'yasya',
      'vex',
      'ember',
      'mochi',
      'nyx',
      'pip',
      'bramble',
      'kumo',
    ]) {
      final px = await _countVisiblePixels(
        'assets/lottie/mascots/$m/$m.lottie',
      );
      results[m] = px;
      // ignore: avoid_print
      print('$m: $px px');
    }
    for (final e in results.entries) {
      expect(
        e.value,
        greaterThan(400),
        reason: '${e.key} rendered too few pixels (${e.value})',
      );
    }
  });
}
