import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

// ignore: depend_on_referenced_packages
import 'package:archive/archive.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_lottie.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:lottie/lottie.dart';

Map<String, dynamic> _extractLottieJson(String path) {
  final raw = File(path).readAsBytesSync();
  final archive = ZipDecoder().decodeBytes(raw);
  final entry = archive.files.firstWhere(
    (f) =>
        f.isFile &&
        f.name.startsWith('animations/') &&
        f.name.endsWith('.json'),
  );
  return jsonDecode(utf8.decode(entry.content as List<int>))
      as Map<String, dynamic>;
}

void main() {
  test('welcome_intochat.lottie exists, is <= 50 KB, has explicit duration markers, and decodes cleanly', () async {
    const path = 'assets/lottie/welcome_intochat.lottie';
    final file = File(path);
    expect(
      file.existsSync(),
      isTrue,
      reason: 'welcome_intochat.lottie must exist',
    );
    expect(file.lengthSync(), lessThanOrEqualTo(51200));

    final json = _extractLottieJson(path);
    final markers = (json['markers'] as List).cast<Map<String, dynamic>>();
    final names = markers.map((m) => m['cm']).toSet();
    expect(names, containsAll(['intro', 'cursor_blink', 'hover', 'exit']));
    for (final m in markers) {
      expect(
        (m['dr'] as num?) ?? 0,
        greaterThan(0),
        reason: 'Marker ${m['cm']} must have dr > 0',
      );
    }

    final norm = IcLottie.normalizeLottieBytes(
      Uint8List.fromList(utf8.encode(jsonEncode(json))),
    );
    final comp = await LottieComposition.fromBytes(norm);
    expect(comp.markers.length, greaterThanOrEqualTo(4));
  });

  test('all 10 mascot .lottie assets pass size, marker, transform-parenting, blink-pivot, and decode ratchets', () async {
    const mascots = [
      'ino',
      'sizzy',
      'yasya',
      'ember',
      'mochi',
      'nyx',
      'pip',
      'bramble',
      'kumo',
      'vex',
    ];
    const requiredMarkers = [
      'idle',
      'listening',
      'thinking',
      'speaking',
      'acting',
      'happy',
      'sleeping',
      'error',
    ];

    for (final id in mascots) {
      final path = 'assets/lottie/mascots/$id/$id.lottie';
      final file = File(path);
      expect(file.existsSync(), isTrue, reason: 'Missing $path');
      expect(
        file.lengthSync(),
        lessThanOrEqualTo(51200),
        reason: '$id.lottie exceeds 50 KB budget',
      );

      final json = _extractLottieJson(path);
      expect(json['w'], 700, reason: '$id.lottie canvas width must be 700');
      expect(json['h'], 700, reason: '$id.lottie canvas height must be 700');

      final markers = (json['markers'] as List).cast<Map<String, dynamic>>();
      final markerNames = markers.map((m) => m['cm']).toSet();
      for (final req in requiredMarkers) {
        expect(
          markerNames,
          contains(req),
          reason: '$id.lottie missing marker $req',
        );
      }
      for (final m in markers) {
        expect(
          (m['dr'] as num?) ?? 0,
          greaterThan(0),
          reason: '$id.lottie marker ${m['cm']} has dr <= 0',
        );
      }

      // Permanent ratchet against PARENT_OFFSET_BUG, ROOT_OFFSET_BUG, and BLINK_ANCHOR_CENTER
      final layers = (json['layers'] as List).cast<Map<String, dynamic>>();
      final byInd = {for (final l in layers) l['ind']: l};
      for (final l in layers) {
        final ks = l['ks'] as Map<String, dynamic>;
        final aProp = ks['a'] as Map<String, dynamic>;
        final pProp = ks['p'] as Map<String, dynamic>;
        final sProp = ks['s'] as Map<String, dynamic>;
        final nm = '${l['nm']}';

        if (l['parent'] != null && aProp['a'] != 1) {
          final parent = byInd[l['parent']];
          if (parent != null) {
            final paProp =
                (parent['ks'] as Map<String, dynamic>)['a']
                    as Map<String, dynamic>;
            if (paProp['a'] != 1) {
              final pa = (paProp['k'] as List)
                  .map((e) => (e as num).toDouble())
                  .toList();
              final la = (aProp['k'] as List)
                  .map((e) => (e as num).toDouble())
                  .toList();
              final lp = pProp['a'] == 1
                  ? (((pProp['k'] as List).first as Map)['s'] as List)
                        .map((e) => (e as num).toDouble())
                        .toList()
                  : (pProp['k'] as List)
                        .map((e) => (e as num).toDouble())
                        .toList();
              if (la[0] == 350.0 && pa[0] == 350.0) {
                expect(
                  lp[0] == 0.0 && lp[1] == 0.0,
                  isFalse,
                  reason:
                      '$id.$nm has PARENT_OFFSET_BUG (p=0,0 under parent.a=350,350)',
                );
              }
              if (la[0] == 350.0 && pa[0] == 50.0) {
                expect(
                  lp[0] == 0.0 && lp[1] == 0.0,
                  isFalse,
                  reason:
                      '$id.$nm has ROOT_OFFSET_BUG (p=0,0 under root.a=50,50)',
                );
              }
            }
          }
        }

        if (RegExp(r'Eye|Face', caseSensitive: false).hasMatch(nm) &&
            sProp['a'] == 1 &&
            aProp['a'] != 1) {
          final la = (aProp['k'] as List)
              .map((e) => (e as num).toDouble())
              .toList();
          expect(
            la[0] == 350.0 && la[1] == 350.0,
            isFalse,
            reason:
                '$id.$nm has BLINK_ANCHOR_CENTER (scales around 350,350 instead of eye center)',
          );
        }
      }

      final norm = IcLottie.normalizeLottieBytes(
        Uint8List.fromList(utf8.encode(jsonEncode(json))),
      );
      final comp = await LottieComposition.fromBytes(norm);
      expect(comp.markers.length, greaterThanOrEqualTo(8));
    }
  });

  test(
    'resolveMarkerRange supports extended moods with graceful fallback',
    () async {
      final json = _extractLottieJson('assets/lottie/mascots/ino/ino.lottie');
      final comp = await LottieComposition.fromBytes(
        IcLottie.normalizeLottieBytes(
          Uint8List.fromList(utf8.encode(jsonEncode(json))),
        ),
      );
      final (wStart, wEnd) = IcLottie.resolveMarkerRange(comp, 'wink');
      expect(wEnd, greaterThan(wStart));
      expect(IcLottie.resolveMarkerRange(comp, 'missing'), (0.0, 1.0));
    },
  );

  testWidgets(
    'IcLottie mounts with intro -> cursor_blink and runtime theme delegates',
    (tester) async {
      Widget wrap(
        IcThemeData theme,
        String marker, {
        required bool loop,
        String? loopMarker,
      }) => IcTheme(
        data: theme,
        child: Directionality(
          textDirection: TextDirection.ltr,
          child: IcLottie(
            asset: 'assets/lottie/welcome_intochat.lottie',
            width: 420,
            height: 64,
            markerName: marker,
            loopMarkerName: loopMarker,
            adaptThemeColors: true,
            loop: loop,
            semanticsLabel: 'Welcome to IntoChat animation',
          ),
        ),
      );

      await tester.pumpWidget(
        wrap(
          IcThemeData.warmPaper(),
          'intro',
          loop: false,
          loopMarker: 'cursor_blink',
        ),
      );
      await tester.pump();
      expect(find.byType(IcLottie), findsOneWidget);

      await tester.pumpWidget(
        wrap(IcThemeData.obsidianInk(), 'cursor_blink', loop: true),
      );
      await tester.pump();
      expect(find.byType(IcLottie), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );
}
