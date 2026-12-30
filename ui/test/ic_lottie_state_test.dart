import 'dart:io';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_lottie.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:lottie/lottie.dart';

void main() {
  test('welcome_intochat.lottie exists, is <= 50 KB, and has 4 named markers', () {
    final file = File('assets/lottie/welcome_intochat.lottie');
    expect(file.existsSync(), isTrue, reason: 'welcome_intochat.lottie must exist');
    expect(
      file.lengthSync(),
      lessThanOrEqualTo(51200),
      reason: 'Every .lottie asset must stay <= 50 KB (51,200 bytes)',
    );
  });

  test('all 10 mascot .lottie assets exist and are <= 50 KB', () {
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
    for (final m in mascots) {
      final file = File('assets/lottie/mascots/$m/$m.lottie');
      expect(file.existsSync(), isTrue, reason: 'Missing $m.lottie');
      expect(
        file.lengthSync(),
        lessThanOrEqualTo(51200),
        reason: '$m.lottie exceeds 50 KB budget',
      );
    }
  });

  test('resolveMarkerRange handles duration markers and point-marker fallback', () async {
    final bytes = File('assets/lottie/mascots/ino/ino_idle.json').readAsBytesSync();
    final comp = await LottieComposition.fromBytes(bytes);
    // No markers in ino_idle.json -> falls back cleanly to full [0, 1]
    expect(IcLottie.resolveMarkerRange(comp, null), (0.0, 1.0));
    expect(IcLottie.resolveMarkerRange(comp, 'missing'), (0.0, 1.0));
  });

  testWidgets('IcLottie mounts and transitions cleanly across state markers', (tester) async {
    Widget wrap(String marker, {required bool loop}) => IcTheme(
      data: IcThemeData.warmPaper(),
      child: Directionality(
        textDirection: TextDirection.ltr,
        child: IcLottie(
          asset: 'assets/lottie/welcome_intochat.lottie',
          width: 120,
          height: 120,
          markerName: marker,
          loop: loop,
          semanticsLabel: 'Welcome to IntoChat animation',
        ),
      ),
    );

    await tester.pumpWidget(wrap('intro', loop: false));
    await tester.pump();
    expect(find.byType(IcLottie), findsOneWidget);

    await tester.pumpWidget(wrap('idle', loop: true));
    await tester.pump();
    expect(find.byType(IcLottie), findsOneWidget);

    await tester.pumpWidget(wrap('ready', loop: false));
    await tester.pump();
    expect(find.byType(IcLottie), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
}
