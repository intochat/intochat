import 'package:flutter/material.dart';

import '../colors/ui_colors.dart';

/// 3D shader/render aesthetic for `BrainScene3D`.
enum IcBrainShaderMode {
  volumetricGlass('volumetric-glass', 'Volumetric Glass'),
  wireframeHud('wireframe-hud', 'Wireframe HUD'),
  architecturalBlueprint('architectural-blueprint', 'Architectural Blueprint'),
  starMapConstellation('star-map-constellation', 'Star-Map Constellation');

  const IcBrainShaderMode(this.id, this.label);
  final String id;
  final String label;
}

/// Shell layout & positioning preset paired with a visual identity.
enum BarLayout {
  floatingGlass('floating-glass', 'Floating Glass Dock'),
  splitTop('split-top', 'Top Bar + Floating Dock'),
  classicBottom('classic-bottom', 'Full-Width Bottom Bar'),
  compactPill('compact-pill', 'Compact Pill Bar');

  const BarLayout(this.id, this.label);
  final String id;
  final String label;

  static BarLayout fromId(String? id) {
    final normalized = switch (id?.trim().toLowerCase()) {
      'floating-dock' || 'floating' => 'floating-glass',
      'split-top-dock' => 'split-top',
      final value => value,
    };
    for (final b in BarLayout.values) {
      if (b.id == normalized) return b;
    }
    return BarLayout.floatingGlass;
  }
}

/// Visual identity preset: all 7 OS UI Identities with wire-compatible string
/// IDs matching C# `DesktopAppState.StylePreset` / settings preferences.
enum IcStylePreset {
  fluentAcrylic(
    'fluent-acrylic',
    'Fluent Acrylic',
    'Warm Mica & WinUI 3 Acrylic glass with specular borders and spring motion.',
    IcBrainShaderMode.volumetricGlass,
    BarLayout.floatingGlass,
  ),
  spatialGlass(
    'spatial-glass',
    'Spatial Glass',
    'Deep translucent VisionOS frosted glass floating over the live 3D brain.',
    IcBrainShaderMode.volumetricGlass,
    BarLayout.splitTop,
  ),
  cyberSynaptic(
    'cyber-synaptic',
    'Cyber Synaptic',
    'Bioluminescent neural void with emerald & cyan synaptic signal glow.',
    IcBrainShaderMode.wireframeHud,
    BarLayout.floatingGlass,
  ),
  warmPaper(
    'warm-paper',
    'Warm Ink & Paper',
    'High-contrast tactile warm paper and ink with crisp 1px hairlines.',
    IcBrainShaderMode.architecturalBlueprint,
    BarLayout.classicBottom,
  ),
  fluentWarmMica(
    'fluent-warm-mica',
    'Fluent Warm Mica',
    'WinUI 3 Warm Espresso & Amber Acrylic with soft specular warmth.',
    IcBrainShaderMode.volumetricGlass,
    BarLayout.floatingGlass,
  ),
  linearCarbon(
    'linear-carbon',
    'Linear Carbon',
    'Hyper-fluid dark carbon with top-lit 1px borders and warm terracotta accent.',
    IcBrainShaderMode.starMapConstellation,
    BarLayout.compactPill,
  ),
  nordicTactical(
    'nordic-tactical',
    'Nordic Tactical',
    '2D/3D architectural blueprint with slate & signal cyan telemetry.',
    IcBrainShaderMode.architecturalBlueprint,
    BarLayout.splitTop,
  );

  const IcStylePreset(
    this.id,
    this.label,
    this.subtitle,
    this.defaultShaderMode,
    this.defaultBarLayout,
  );

  final String id;
  final String label;
  final String subtitle;
  final IcBrainShaderMode defaultShaderMode;
  final BarLayout defaultBarLayout;

  String get summary => subtitle;
  String get description => subtitle;

  /// Position in the C# `StylePreset` enum, which is the JSON value of the
  /// typed appearance aggregate's `preset` field.
  int get wireValue => index;

  static IcStylePreset fromId(String? id) {
    if (id == 'intochat') return IcStylePreset.warmPaper;
    for (final p in IcStylePreset.values) {
      if (p.id == id) return p;
    }
    return IcStylePreset.warmPaper;
  }
}

/// The one presentation of the three appearance modes shared by the OS bar,
/// Settings, and the typed brain appearance aggregate.
extension IcThemeModeAppearance on ThemeMode {
  String get appearanceLabel => switch (this) {
    ThemeMode.light => 'Light',
    ThemeMode.dark => 'Dark',
    ThemeMode.system => 'Auto',
  };

  /// The id Settings stores in `os.settings` (`themeMode`).
  String get appearanceId => switch (this) {
    ThemeMode.light => 'light',
    ThemeMode.dark => 'dark',
    ThemeMode.system => 'auto',
  };

  /// Position in the C# `ThemeMode` enum (`Auto`, `Light`, `Dark`), which is
  /// the JSON value of the typed appearance aggregate's `mode` field.
  int get appearanceWireValue => switch (this) {
    ThemeMode.light => 1,
    ThemeMode.dark => 2,
    ThemeMode.system => 0,
  };
}

/// Desktop background tones (Settings > Desktop & Dock).
enum DesktopTone { cream, sand, peat, ink }

extension DesktopToneColor on DesktopTone {
  String get label => switch (this) {
    DesktopTone.cream => 'Cream',
    DesktopTone.sand => 'Sand',
    DesktopTone.peat => 'Peat',
    DesktopTone.ink => 'Ink',
  };

  Color color(UiColors c) => switch (c.preset) {
    IcStylePreset.fluentAcrylic =>
      c.isDark ? const Color(0xFF0A0D14) : const Color(0xFFEDEBE4),
    IcStylePreset.spatialGlass =>
      c.isDark ? const Color(0xFF060913) : const Color(0xFFE2E8F0),
    IcStylePreset.cyberSynaptic => const Color(0xFF04080B),
    IcStylePreset.fluentWarmMica =>
      c.isDark ? const Color(0xFF120F0C) : const Color(0xFFF3EFE8),
    IcStylePreset.linearCarbon => const Color(0xFF08090C),
    IcStylePreset.nordicTactical =>
      c.isDark ? const Color(0xFF0B0F14) : const Color(0xFFE2E8F0),
    IcStylePreset.warmPaper => switch (this) {
      DesktopTone.cream =>
        c.isDark ? const Color(0xFF1D1914) : const Color(0xFFF2EFE9),
      DesktopTone.sand =>
        c.isDark ? const Color(0xFF231E17) : const Color(0xFFE6DFD2),
      DesktopTone.peat =>
        c.isDark ? const Color(0xFF17120E) : const Color(0xFF3B3228),
      DesktopTone.ink =>
        c.isDark ? const Color(0xFF0D0B08) : const Color(0xFF2A251E),
    },
  };
}

