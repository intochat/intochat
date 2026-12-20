import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/widgets/ino/living_mascot.dart';

void main() {
  group('Living Mascots Lottie asset budget & schema', () {
    test(
      'all 24 Lottie files exist, are v5.7.4 60fps JSON, and <= 51,200 B',
      () {
        var checked = 0;
        for (final mascot in MascotId.values) {
          final persona = MascotPersonas.of(mascot);
          for (final state in InoPersonaState.values) {
            final relPath = persona.assetPathFor(state);
            final file = File(relPath);
            expect(
              file.existsSync(),
              isTrue,
              reason: 'Missing mascot Lottie asset: $relPath',
            );

            final bytes = file.lengthSync();
            expect(
              bytes,
              lessThanOrEqualTo(51200),
              reason: '$relPath exceeds 51,200 byte budget ($bytes bytes)',
            );
            expect(
              bytes,
              greaterThan(100),
              reason: '$relPath is unexpectedly empty',
            );

            final decoded =
                jsonDecode(file.readAsStringSync()) as Map<String, dynamic>;
            expect(
              decoded['v'],
              '5.7.4',
              reason: '$relPath must be Lottie v5.7.4',
            );
            expect(decoded['fr'], 60, reason: '$relPath must be 60fps');
            expect(decoded['layers'], isA<List<dynamic>>());
            expect((decoded['layers'] as List<dynamic>).isNotEmpty, isTrue);
            checked++;
          }
        }
        expect(checked, 24);
      },
    );
  });

  group('MascotPersona Option 2B metadata & flavor toggle', () {
    test('resolves all 3 mascots and respects matchPersonalityFlavor', () {
      expect(MascotId.fromId('sizzy'), MascotId.sizzy);
      expect(MascotId.fromId('YASYA'), MascotId.yasya);
      expect(MascotId.fromId('unknown'), MascotId.ino);

      final sizzy = MascotPersonas.of(MascotId.sizzy);
      expect(
        sizzy.labelFor(InoPersonaState.happy, matchPersonalityFlavor: true),
        'Purr-fect!',
      );
      expect(
        sizzy.labelFor(InoPersonaState.happy, matchPersonalityFlavor: false),
        'Done',
      );
      expect(
        sizzy.greeting(matchPersonalityFlavor: false),
        MascotPersonas.ino.greeting(matchPersonalityFlavor: false),
      );
    });
  });

  group('LivingMascot Living Mascot widget rendering', () {
    testWidgets('renders all 3 mascots across all 8 states', (tester) async {
      for (final mascot in MascotId.values) {
        for (final state in InoPersonaState.values) {
          await tester.pumpWidget(
            MaterialApp(
              home: Scaffold(
                body: Center(
                  child: LivingMascot(
                    mascot: mascot,
                    personaState: state,
                    audioLevel: state == InoPersonaState.listening ? 0.65 : 0.0,
                  ),
                ),
              ),
            ),
          );
          await tester.pump();
          expect(find.byType(LivingMascot), findsOneWidget);
        }
      }
    });

    testWidgets('respects reduced-motion freeze and controller updates', (
      tester,
    ) async {
      final controller = InoPersonaController(
        initialMascot: MascotId.yasya,
        initialState: InoPersonaState.idle,
      );
      addTearDown(controller.dispose);

      await tester.pumpWidget(
        MaterialApp(
          home: MediaQuery(
            data: const MediaQueryData(disableAnimations: true),
            child: Scaffold(
              body: Center(child: LivingMascot(controller: controller)),
            ),
          ),
        ),
      );
      await tester.pump();

      controller.setState(InoPersonaState.happy);
      controller.setAudioLevel(0.8);
      controller.setMascot(MascotId.sizzy);
      controller.setMatchPersonalityFlavor(false);
      await tester.pump();

      expect(controller.mascot, MascotId.sizzy);
      expect(controller.personaState, InoPersonaState.happy);
      expect(controller.matchPersonalityFlavor, isFalse);
      expect(find.byType(LivingMascot), findsOneWidget);
    });
  });
}
