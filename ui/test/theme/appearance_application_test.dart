import 'package:flutter/material.dart' show Brightness, ThemeMode;
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  group('appearance applies to the shell', () {
    test(
      'theme mode, preset and desktop tone arrive from os.settings',
      () async {
        final controller = BrainSessionController(
          brainId: 'brain-1',
          reconnectDelay: const Duration(hours: 1),
          loadProjection: (_) async => const DesktopShellProjection(),
          watchNode: (_, _) => const Stream<void>.empty(),
          watchSignal: (_, _, _) => const Stream<Map<String, dynamic>>.empty(),
          readContract: (contract, key, method) async {
            if (method == 'Read' && key == 'settings') {
              return {
                'themeMode': 'light',
                'stylePreset': 'linear-carbon',
                'barLayout': 'compact-pill',
                'desktopTone': 'peat',
                'variables': const <Object>[
                  {
                    'key': 'settings.toggle.bar-notifications',
                    'value': 'false',
                  },
                  {'key': 'settings.toggle.bar-compute', 'value': 'false'},
                  {'key': 'settings.toggle.bar-clock', 'value': 'true'},
                  {'key': 'ui.accent', 'value': 'cobalt'},
                  {'key': 'ui.density', 'value': 'compact'},
                  {'key': 'ui.radius', 'value': 'pill'},
                  {'key': 'ui.motion', 'value': 'reduced'},
                ],
              };
            }
            return null;
          },
          desktopEnabled: true,
        );
        addTearDown(controller.dispose);

        await Future<void>.delayed(Duration.zero);
        await Future<void>.delayed(Duration.zero);

        final prefs = controller.preferences.value;
        expect(prefs.themeMode, ThemeMode.light);
        expect(prefs.stylePreset, IcStylePreset.linearCarbon);
        expect(prefs.desktopTone, DesktopTone.peat);
        expect(prefs.showBarNotifications, isFalse);
        expect(prefs.showBarCompute, isFalse);
        expect(prefs.showBarClock, isTrue);
        expect(prefs.accent, 'cobalt');
        expect(prefs.density, 'compact');
        expect(prefs.radius, 'pill');
        expect(prefs.motion, 'reduced');
      },
    );

    test(
      'an unknown stored preset resolves to Warm Paper like the C# aggregate',
      () async {
        final controller = BrainSessionController(
          brainId: 'brain-1',
          reconnectDelay: const Duration(hours: 1),
          loadProjection: (_) async => const DesktopShellProjection(),
          watchNode: (_, _) => const Stream<void>.empty(),
          watchSignal: (_, _, _) => const Stream<Map<String, dynamic>>.empty(),
          readContract: (contract, key, method) async {
            if (method == 'Read' && key == 'settings') {
              return {
                'themeMode': 'auto',
                'stylePreset': 'mystery-identity',
                'barLayout': 'floating-glass',
                'variables': const <Object>[],
              };
            }
            return null;
          },
          desktopEnabled: true,
        );
        addTearDown(controller.dispose);

        await Future<void>.delayed(Duration.zero);
        await Future<void>.delayed(Duration.zero);

        expect(
          controller.preferences.value.stylePreset,
          IcStylePreset.warmPaper,
        );
      },
    );

    test('the wire identities and modes mirror the C# aggregate', () {
      expect(IcStylePreset.values.map((preset) => preset.id), [
        'fluent-acrylic',
        'spatial-glass',
        'cyber-synaptic',
        'warm-paper',
        'fluent-warm-mica',
        'linear-carbon',
        'nordic-tactical',
      ]);
      expect(IcStylePreset.values.map((preset) => preset.wireValue), [
        0,
        1,
        2,
        3,
        4,
        5,
        6,
      ]);
      expect(
        [
          ThemeMode.system.appearanceWireValue,
          ThemeMode.light.appearanceWireValue,
          ThemeMode.dark.appearanceWireValue,
        ],
        [0, 1, 2],
      );
      expect(ThemeMode.system.appearanceLabel, 'Auto');
      expect(ThemeMode.system.appearanceId, 'auto');
      expect(ThemeMode.light.appearanceId, 'light');
      expect(ThemeMode.dark.appearanceId, 'dark');
    });

    test('each preset keeps its identity and each tone paints differently', () {
      final light = UiColors.forPreset(IcStylePreset.linearCarbon, dark: true);
      expect(light.preset, IcStylePreset.linearCarbon);

      final seeds = UiThemeSeeds.forPreset(
        IcStylePreset.nordicTactical,
        brightness: Brightness.dark,
      );
      expect(seeds.preset, IcStylePreset.nordicTactical);
      expect(seeds.brightness, Brightness.dark);

      final tones = {
        for (final tone in DesktopTone.values) light.desktopTone(tone),
      };
      expect(tones, hasLength(DesktopTone.values.length));
    });

    test(
      'dark and light modes resolve different brightness for one preset',
      () {
        final dark = UiThemeSeeds.forPreset(
          IcStylePreset.warmPaper,
          brightness: Brightness.dark,
        );
        final light = UiThemeSeeds.forPreset(
          IcStylePreset.warmPaper,
          brightness: Brightness.light,
        );
        expect(dark.preset, light.preset);
        expect(dark.brightness, isNot(light.brightness));
        expect(dark.accent, isNot(light.accent));
      },
    );
  });
}
