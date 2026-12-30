import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

double _contrastRatio(Color a, Color b) {
  final l1 = a.computeLuminance();
  final l2 = b.computeLuminance();
  final lighter = l1 > l2 ? l1 : l2;
  final darker = l1 > l2 ? l2 : l1;
  return (lighter + 0.05) / (darker + 0.05);
}

void main() {
  test('WarmPaper and WarmInk V8 palettes satisfy light/dark brightness and contrast invariants', () {
    final light = IcThemeData.warmPaper();
    final dark = IcThemeData.obsidianInk();

    expect(light.brightness, Brightness.light);
    expect(dark.brightness, Brightness.dark);

    expect(
      light.colors.canvas.computeLuminance(),
      greaterThan(light.colors.ink.computeLuminance()),
    );
    expect(
      dark.colors.ink.computeLuminance(),
      greaterThan(dark.colors.canvas.computeLuminance()),
    );
    expect(
      _contrastRatio(light.colors.ink, light.colors.canvas),
      greaterThanOrEqualTo(4.5),
    );
    expect(
      _contrastRatio(dark.colors.ink, dark.colors.canvas),
      greaterThanOrEqualTo(4.5),
    );
    expect(light.colors.accent, isNot(light.colors.canvas));
    expect(dark.colors.accent, isNot(dark.colors.canvas));
  });

  test('All 7 curated V8 presets and legacy aliases resolve with accessible foreground contrast', () {
    const curatedPresets = [
      'warm-paper',
      'warm-ink',
      'nordic-slate',
      'forest-moss',
      'terracotta',
      'amethyst',
      'monochrome',
    ];
    const legacyAliases = [
      'fluent-acrylic',
      'linear-carbon',
      'nordic-tactical',
      'cyber-synaptic',
    ];

    for (final preset in [...curatedPresets, ...legacyAliases]) {
      for (final brightness in Brightness.values) {
        final p = IcPalette.forPreset(preset, brightness);
        expect(
          _contrastRatio(p.ink, p.canvas),
          greaterThanOrEqualTo(4.5),
          reason: '$preset ($brightness): ink on canvas must meet WCAG AA',
        );
        expect(
          _contrastRatio(p.ink, p.surface),
          greaterThanOrEqualTo(4.5),
          reason: '$preset ($brightness): ink on surface must meet WCAG AA',
        );
        expect(
          _contrastRatio(p.inkSecondary, p.surface),
          greaterThanOrEqualTo(3.0),
          reason:
              '$preset ($brightness): inkSecondary on surface must remain legible',
        );
        expect(
          _contrastRatio(p.onAccent, p.accent),
          greaterThanOrEqualTo(3.0),
          reason:
              '$preset ($brightness): onAccent on accent must remain legible',
        );
        expect(
          _contrastRatio(p.onBubbleMine, p.bubbleMine),
          greaterThanOrEqualTo(4.5),
          reason:
              '$preset ($brightness): onBubbleMine on bubbleMine must meet WCAG AA',
        );
      }
    }

    final distinctAccents = {
      IcPalette.forPreset('nordic-slate', Brightness.dark).accent,
      IcPalette.forPreset('terracotta', Brightness.light).accent,
      IcPalette.forPreset('amethyst', Brightness.dark).accent,
    };
    expect(distinctAccents.length, 3);
  });

  test(
    'V8 typography exposes 4 font voices, 16 roles, and 3 density modes',
    () {
      final compact = IcThemeData.warmPaper(density: IcDensityMode.compact);
      final comfortable = IcThemeData.warmPaper(
        density: IcDensityMode.comfortable,
      );
      final spacious = IcThemeData.warmPaper(density: IcDensityMode.spacious);

      expect(comfortable.type.editorialTitle.fontFamily, 'Newsreader');
      expect(comfortable.type.display.fontFamily, 'Plus Jakarta Sans');
      expect(comfortable.type.body.fontFamily, 'Inter');
      expect(comfortable.type.codeBlock.fontFamily, 'JetBrains Mono');
      expect(comfortable.type.overline.fontFamily, 'JetBrains Mono');
      expect(comfortable.type.keyCap.fontFamily, 'JetBrains Mono');

      expect(
        compact.type.body.fontSize!,
        lessThan(comfortable.type.body.fontSize!),
      );
      expect(
        comfortable.type.body.fontSize!,
        lessThan(spacious.type.body.fontSize!),
      );
      expect(
        compact.densityTokens.rowHeight,
        lessThan(comfortable.densityTokens.rowHeight),
      );
      expect(
        comfortable.densityTokens.rowHeight,
        lessThan(spacious.densityTokens.rowHeight),
      );
      expect(
        comfortable.type.forRole('editorialTitle'),
        comfortable.type.editorialTitle,
      );
      expect(comfortable.type.forRole('keyCap'), comfortable.type.keyCap);
    },
  );

  test(
    'IcIcon resolves Phosphor SVGs and IcAssetResolver resolves 4 tiers',
    () {
      expect(
        IcIcon.resolvePhosphorAsset('caret-down'),
        'assets/icons/phosphor/caret-down.svg',
      );
      expect(
        IcIcon.resolvePhosphorAsset('gear-fill'),
        'assets/icons/phosphor/gear-fill.svg',
      );
      expect(
        IcIcon.resolvePhosphorAsset('settings'),
        'assets/icons/phosphor/gear.svg',
      );
      expect(
        IcIcon.resolvePhosphorAsset('sparkles'),
        'assets/icons/phosphor/sparkle.svg',
      );

      final brand = IcAssetResolver.resolve('brand:openai');
      expect(brand.path, 'assets/icons/brands-svg/openai.svg');
      expect(brand.isSvg, isTrue);
      expect(brand.needsContrastWell, isTrue);

      final devicon = IcAssetResolver.resolve('devicon:dotnet');
      expect(devicon.path, 'assets/icons/devicons/dotnet.svg');
      expect(devicon.isSvg, isTrue);

      final app = IcAssetResolver.resolve('app:chat', isAppTile: true);
      expect(app.path, 'assets/icons/svg/chat.svg');

      final studio = IcAssetResolver.resolve('studio:figcraft');
      expect(studio.path, 'assets/brands/artcraft/figcraft.png');
    },
  );

  test('V8.1 blur scale, shell radii, destructive button surface, and elevation invariants hold', () {
    final light = IcThemeData.warmPaper();
    final dark = IcThemeData.obsidianInk();

    expect(light.blur.bar, greaterThan(0));
    expect(light.blur.bar, lessThan(light.blur.pill));
    expect(light.blur.pill, lessThan(light.blur.shell));
    expect(light.blur.shell, lessThan(light.blur.chrome));

    expect(light.radii.shellPane, greaterThan(0));
    expect(light.radii.shellWindow, greaterThan(light.radii.shellPane));
    expect(light.radii.cardV81, greaterThan(0));

    for (final theme in [light, dark]) {
      final danger = theme.colors.buttonSurface(
        IcButtonTone.dangerPrimary,
        hovered: false,
        pressed: false,
        enabled: true,
      );
      final primary = theme.colors.buttonSurface(
        IcButtonTone.primary,
        hovered: false,
        pressed: false,
        enabled: true,
      );
      expect(danger.fill, isNot(primary.fill));
      expect(
        _contrastRatio(danger.ink, danger.fill),
        greaterThanOrEqualTo(3.0),
      );
    }

    expect(
      IcElevation.forBrightness(Brightness.dark).md.first.color,
      isNot(IcElevation.forBrightness(Brightness.light).md.first.color),
    );
  });
}
