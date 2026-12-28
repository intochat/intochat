import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/theme/figcraft_tokens.g.dart' as fc;
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  test(
    'WarmPaper and WarmInk V8 palettes expose sovereign FigCraft tokens',
    () {
      final light = IcThemeData.warmPaper();
      final dark = IcThemeData.obsidianInk();

      expect(light.brightness, Brightness.light);
      expect(light.colors.canvas, fc.IcSemantic.surfacePage);
      expect(light.colors.accent, fc.IcSemantic.accentPrimary);
      expect(dark.brightness, Brightness.dark);
      expect(dark.colors.canvas, fc.IcSemanticWarmInkDark.surfacePage);
      expect(dark.colors.accent, fc.IcSemanticWarmInkDark.accentPrimary);
    },
  );

  test('All 7 curated V8 presets and legacy aliases resolve cleanly', () {
    for (final preset in const [
      'warm-paper',
      'warm-ink',
      'nordic-slate',
      'forest-moss',
      'terracotta',
      'amethyst',
      'monochrome',
      'fluent-acrylic',
      'linear-carbon',
      'nordic-tactical',
      'cyber-synaptic',
    ]) {
      final light = IcPalette.forPreset(preset, Brightness.light);
      final dark = IcPalette.forPreset(preset, Brightness.dark);
      expect(light.canvas, isNotNull);
      expect(dark.canvas, isNotNull);
    }
    expect(
      IcPalette.forPreset('nordic-slate', Brightness.dark).accent,
      fc.IcSemanticNordicSlateDark.accentPrimary,
    );
    expect(
      IcPalette.forPreset('terracotta', Brightness.light).accent,
      fc.IcSemanticTerracottaLight.accentPrimary,
    );
    expect(
      IcPalette.forPreset('amethyst', Brightness.dark).accent,
      fc.IcSemanticAmethystDark.accentPrimary,
    );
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
      expect(compact.densityTokens.rowHeight, fc.IcDensity.rowHeight);
      expect(
        comfortable.densityTokens.rowHeight,
        fc.IcDensityComfortable.rowHeight,
      );
      expect(spacious.densityTokens.rowHeight, fc.IcDensitySpacious.rowHeight);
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

  test('V8.1 Vellum surfaces, blurs, radii, and destructive tokens are populated across all 7 presets', () {
    for (final preset in const [
      'warm-paper',
      'warm-ink',
      'nordic-slate',
      'forest-moss',
      'terracotta',
      'amethyst',
      'monochrome',
    ]) {
      for (final brightness in Brightness.values) {
        final p = IcPalette.forPreset(preset, brightness);
        expect(p.vellum, isNot(const Color(0xFF000000)));
        expect(p.vellumSidebar, isNot(const Color(0xFF000000)));
        expect(p.vellumPill, isNot(const Color(0xFF000000)));
        expect(p.borderSpecular2, isNot(const Color(0xFF000000)));
        expect(p.destructiveBtn, isNot(const Color(0xFF000000)));
        expect(p.windowFocusHalo, isNot(const Color(0xFF000000)));
      }
    }

    final light = IcThemeData.warmPaper();
    final dark = IcThemeData.obsidianInk();
    expect(light.blur.bar, 16);
    expect(light.blur.pill, 20);
    expect(light.blur.shell, 26);
    expect(light.blur.chrome, 30);
    expect(light.radii.shellWindow, 24);
    expect(light.radii.shellPane, 16);
    expect(light.radii.cardV81, 16);
    expect(
      dark.colors
          .buttonSurface(
            IcButtonTone.dangerPrimary,
            hovered: false,
            pressed: false,
            enabled: true,
          )
          .fill,
      fc.IcSemanticWarmInkDark.statusDestructiveBtn,
    );
    expect(
      IcElevation.forBrightness(Brightness.dark).md.first.color,
      isNot(IcElevation.forBrightness(Brightness.light).md.first.color),
    );
  });
}
