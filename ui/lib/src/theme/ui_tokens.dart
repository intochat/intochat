// ignore_for_file: prefer_initializing_formals

import 'dart:ui';

import 'package:flutter/material.dart';

import '../generated/figcraft_tokens.g.dart';
import 'ui_colors.dart';

export '../generated/figcraft_tokens.g.dart'
    show
        IcFoundation,
        IcSemantic,
        IcSemanticWarmPaperDark,
        IcDensity,
        IcDensityComfortable,
        IcDensitySpacious;

/// Alias for [IcDensity], which FigCraft exports as the `Compact` mode base class.
typedef IcDensityCompact = IcDensity;

/// Spatial density scale for spacing, row heights, paddings, and control heights.
enum UiDensity {
  compact(0.82, 'compact', 'Compact'),
  comfortable(1.0, 'comfortable', 'Comfortable'),
  spacious(1.18, 'spacious', 'Spacious');

  const UiDensity(this.factor, this.id, this.label);

  /// Multiplier applied to general spacing tokens.
  final double factor;

  /// Canonical persisted wire identifier (`compact`, `comfortable`, `spacious`).
  final String id;

  /// Human-readable display label.
  final String label;

  /// Resolves a stored density identifier, defaulting to [UiDensity.comfortable].
  static UiDensity fromId(String? raw) {
    final normalized = raw?.trim().toLowerCase();
    for (final value in values) {
      if (value.id == normalized) return value;
    }
    return UiDensity.comfortable;
  }
}

/// Unified spatial, geometry, sizing, and motion design tokens carried on
/// [ThemeData.extensions], backed by FigCraft `IcFoundation` and `IcDensity`.
@immutable
class UiTokens extends ThemeExtension<UiTokens> {
  const UiTokens({
    this.p2 = IcFoundation.space2,
    this.p4 = IcFoundation.space4,
    this.p6 = IcFoundation.space6,
    this.p8 = IcFoundation.space8,
    this.p10 = IcFoundation.space10,
    this.p12 = IcFoundation.space12,
    this.p14 = IcFoundation.space14,
    this.p16 = IcFoundation.space16,
    this.p18 = IcFoundation.space18,
    this.p20 = IcFoundation.space20,
    this.p24 = IcFoundation.space24,
    this.p28 = IcFoundation.space28,
    this.p32 = IcFoundation.space32,
    this.p40 = IcFoundation.space40,
    this.p48 = IcFoundation.space48,
    this.p56 = IcFoundation.space56,
    this.spaceSmall = IcFoundation.space8,
    this.spaceMedium = IcFoundation.space16,
    this.spaceLarge = IcFoundation.space24,
    this.bar = IcFoundation.radiusBar,
    this.xs = IcFoundation.radiusXs,
    this.sm = IcFoundation.radiusSm,
    this.button = IcFoundation.radiusButton,
    this.input = IcFoundation.radiusInput,
    this.card = IcFoundation.radiusCard,
    this.window = IcFoundation.radiusWindow,
    this.panel = IcFoundation.radiusPanel,
    this.bubble = IcFoundation.radiusBubble,
    this.pill = IcFoundation.radiusPill,
    this.controlRadius = IcFoundation.radiusButton,
    this.surfaceRadius = IcFoundation.radiusBubble,
    this.radiusSmall = IcFoundation.radiusSm,
    this.fieldRadius = IcFoundation.radiusInput,
    this.panelRadius = IcFoundation.radiusCard,
    this.modalRadius = IcFoundation.radiusPanel,
    this.buttonHeight = IcDensityComfortable.controlHeightMd,
    this.buttonSmallHeight = IcDensityComfortable.controlHeightSm,
    this.buttonLargeHeight = IcDensityComfortable.controlHeightLg,
    this.iconButtonSize = IcDensityComfortable.controlIconBtn,
    this.iconButtonSmallSize = IcDensityComfortable.controlIconBtnSm,
    this.inputHeight = IcDensityComfortable.controlHeightMd,
    this.titleBarHeight = 38,
    this.osBarHeight = 32,
    this.rowHeight = IcDensityComfortable.rowHeight,
    this.rowTableHeight = IcDensityComfortable.rowTableHeight,
    this.controlPadXSm = IcDensityComfortable.controlPadXSm,
    this.controlPadXMd = IcDensityComfortable.controlPadXMd,
    this.cardPad = IcDensityComfortable.cardPad,
    this.sheetPad = IcDensityComfortable.sheetPad,
    this.tagPillHeight = 22,
    this.ease = const Cubic(0.2, 0.8, 0.2, 1),
    this.spring = const Cubic(0.16, 1.0, 0.3, 1.0),
    this.fast = const Duration(milliseconds: 120),
    this.base = const Duration(milliseconds: 200),
    this.slow = const Duration(milliseconds: 340),
    this.quick = const Duration(milliseconds: 120),
    this.standard = const Duration(milliseconds: 200),
    this.spinner = const Duration(milliseconds: 900),
    this.pulse = const Duration(milliseconds: 1400),
    this.skeleton = const Duration(milliseconds: 1100),
    this.typing = const Duration(milliseconds: 1000),
    this.hintDelay = const Duration(milliseconds: 350),
  });

  final double p2,
      p4,
      p6,
      p8,
      p10,
      p12,
      p14,
      p16,
      p18,
      p20,
      p24,
      p28,
      p32,
      p40,
      p48,
      p56;
  final double spaceSmall, spaceMedium, spaceLarge;
  final double bar, xs, sm, button, input, card, window, panel, bubble, pill;
  final double controlRadius,
      surfaceRadius,
      radiusSmall,
      fieldRadius,
      panelRadius,
      modalRadius;
  final double buttonHeight,
      buttonSmallHeight,
      buttonLargeHeight,
      iconButtonSize,
      iconButtonSmallSize,
      inputHeight,
      titleBarHeight,
      osBarHeight,
      rowHeight,
      rowTableHeight,
      controlPadXSm,
      controlPadXMd,
      cardPad,
      sheetPad,
      tagPillHeight;
  final Duration fast,
      base,
      slow,
      quick,
      standard,
      spinner,
      pulse,
      skeleton,
      typing,
      hintDelay;
  final Curve ease, spring;

  static const defaults = UiTokens();

  /// Compact density preset backed directly by FigCraft [IcDensityCompact].
  static const compact = UiTokens(
    spaceSmall: 7,
    spaceMedium: 13,
    spaceLarge: 20,
    buttonSmallHeight: IcDensityCompact.controlHeightSm,
    buttonHeight: IcDensityCompact.controlHeightMd,
    buttonLargeHeight: IcDensityCompact.controlHeightLg,
    iconButtonSize: IcDensityCompact.controlIconBtn,
    iconButtonSmallSize: IcDensityCompact.controlIconBtnSm,
    inputHeight: IcDensityCompact.controlHeightMd,
    rowHeight: IcDensityCompact.rowHeight,
    rowTableHeight: IcDensityCompact.rowTableHeight,
    controlPadXSm: IcDensityCompact.controlPadXSm,
    controlPadXMd: IcDensityCompact.controlPadXMd,
    cardPad: IcDensityCompact.cardPad,
    sheetPad: IcDensityCompact.sheetPad,
  );

  /// Comfortable density preset backed directly by FigCraft [IcDensityComfortable].
  static const comfortable = defaults;

  /// Spacious density preset backed directly by FigCraft [IcDensitySpacious].
  static const spacious = UiTokens(
    spaceSmall: 9,
    spaceMedium: 19,
    spaceLarge: 28,
    buttonSmallHeight: IcDensitySpacious.controlHeightSm,
    buttonHeight: IcDensitySpacious.controlHeightMd,
    buttonLargeHeight: IcDensitySpacious.controlHeightLg,
    iconButtonSize: IcDensitySpacious.controlIconBtn,
    iconButtonSmallSize: IcDensitySpacious.controlIconBtnSm,
    inputHeight: IcDensitySpacious.controlHeightMd,
    rowHeight: IcDensitySpacious.rowHeight,
    rowTableHeight: IcDensitySpacious.rowTableHeight,
    controlPadXSm: IcDensitySpacious.controlPadXSm,
    controlPadXMd: IcDensitySpacious.controlPadXMd,
    cardPad: IcDensitySpacious.cardPad,
    sheetPad: IcDensitySpacious.sheetPad,
  );

  /// Returns the canonical FigCraft-backed [UiTokens] preset for [density].
  static UiTokens forDensity(UiDensity density) => switch (density) {
    UiDensity.compact => compact,
    UiDensity.comfortable => comfortable,
    UiDensity.spacious => spacious,
  };

  static UiTokens of(BuildContext context) =>
      Theme.of(context).extension<UiTokens>() ?? defaults;

  @override
  UiTokens copyWith({
    double? p2,
    double? p4,
    double? p6,
    double? p8,
    double? p10,
    double? p12,
    double? p14,
    double? p16,
    double? p18,
    double? p20,
    double? p24,
    double? p28,
    double? p32,
    double? p40,
    double? p48,
    double? p56,
    double? spaceSmall,
    double? spaceMedium,
    double? spaceLarge,
    double? bar,
    double? xs,
    double? sm,
    double? button,
    double? input,
    double? card,
    double? window,
    double? panel,
    double? bubble,
    double? pill,
    double? controlRadius,
    double? surfaceRadius,
    double? radiusSmall,
    double? fieldRadius,
    double? panelRadius,
    double? modalRadius,
    double? buttonHeight,
    double? buttonSmallHeight,
    double? buttonLargeHeight,
    double? iconButtonSize,
    double? iconButtonSmallSize,
    double? inputHeight,
    double? titleBarHeight,
    double? osBarHeight,
    double? rowHeight,
    double? rowTableHeight,
    double? controlPadXSm,
    double? controlPadXMd,
    double? cardPad,
    double? sheetPad,
    double? tagPillHeight,
    Curve? ease,
    Curve? spring,
    Duration? fast,
    Duration? base,
    Duration? slow,
    Duration? quick,
    Duration? standard,
  }) => UiTokens(
    p2: p2 ?? this.p2,
    p4: p4 ?? this.p4,
    p6: p6 ?? this.p6,
    p8: p8 ?? this.p8,
    p10: p10 ?? this.p10,
    p12: p12 ?? this.p12,
    p14: p14 ?? this.p14,
    p16: p16 ?? this.p16,
    p18: p18 ?? this.p18,
    p20: p20 ?? this.p20,
    p24: p24 ?? this.p24,
    p28: p28 ?? this.p28,
    p32: p32 ?? this.p32,
    p40: p40 ?? this.p40,
    p48: p48 ?? this.p48,
    p56: p56 ?? this.p56,
    spaceSmall: spaceSmall ?? this.spaceSmall,
    spaceMedium: spaceMedium ?? this.spaceMedium,
    spaceLarge: spaceLarge ?? this.spaceLarge,
    bar: bar ?? this.bar,
    xs: xs ?? this.xs,
    sm: sm ?? this.sm,
    button: button ?? this.button,
    input: input ?? this.input,
    card: card ?? this.card,
    window: window ?? this.window,
    panel: panel ?? this.panel,
    bubble: bubble ?? this.bubble,
    pill: pill ?? this.pill,
    controlRadius: controlRadius ?? this.controlRadius,
    surfaceRadius: surfaceRadius ?? this.surfaceRadius,
    radiusSmall: radiusSmall ?? this.radiusSmall,
    fieldRadius: fieldRadius ?? this.fieldRadius,
    panelRadius: panelRadius ?? this.panelRadius,
    modalRadius: modalRadius ?? this.modalRadius,
    buttonHeight: buttonHeight ?? this.buttonHeight,
    buttonSmallHeight: buttonSmallHeight ?? this.buttonSmallHeight,
    buttonLargeHeight: buttonLargeHeight ?? this.buttonLargeHeight,
    iconButtonSize: iconButtonSize ?? this.iconButtonSize,
    iconButtonSmallSize: iconButtonSmallSize ?? this.iconButtonSmallSize,
    inputHeight: inputHeight ?? this.inputHeight,
    titleBarHeight: titleBarHeight ?? this.titleBarHeight,
    osBarHeight: osBarHeight ?? this.osBarHeight,
    rowHeight: rowHeight ?? this.rowHeight,
    rowTableHeight: rowTableHeight ?? this.rowTableHeight,
    controlPadXSm: controlPadXSm ?? this.controlPadXSm,
    controlPadXMd: controlPadXMd ?? this.controlPadXMd,
    cardPad: cardPad ?? this.cardPad,
    sheetPad: sheetPad ?? this.sheetPad,
    tagPillHeight: tagPillHeight ?? this.tagPillHeight,
    ease: ease ?? this.ease,
    spring: spring ?? this.spring,
    fast: fast ?? this.fast,
    base: base ?? this.base,
    slow: slow ?? this.slow,
    quick: quick ?? this.quick,
    standard: standard ?? this.standard,
  );

  @override
  UiTokens lerp(UiTokens? other, double t) {
    if (other == null) return this;
    if (t == 0.0) return this;
    if (t == 1.0) return other;
    return UiTokens(
      p2: lerpDouble(p2, other.p2, t)!,
      p4: lerpDouble(p4, other.p4, t)!,
      p6: lerpDouble(p6, other.p6, t)!,
      p8: lerpDouble(p8, other.p8, t)!,
      p10: lerpDouble(p10, other.p10, t)!,
      p12: lerpDouble(p12, other.p12, t)!,
      p14: lerpDouble(p14, other.p14, t)!,
      p16: lerpDouble(p16, other.p16, t)!,
      p18: lerpDouble(p18, other.p18, t)!,
      p20: lerpDouble(p20, other.p20, t)!,
      p24: lerpDouble(p24, other.p24, t)!,
      p28: lerpDouble(p28, other.p28, t)!,
      p32: lerpDouble(p32, other.p32, t)!,
      p40: lerpDouble(p40, other.p40, t)!,
      p48: lerpDouble(p48, other.p48, t)!,
      p56: lerpDouble(p56, other.p56, t)!,
      spaceSmall: lerpDouble(spaceSmall, other.spaceSmall, t)!,
      spaceMedium: lerpDouble(spaceMedium, other.spaceMedium, t)!,
      spaceLarge: lerpDouble(spaceLarge, other.spaceLarge, t)!,
      bar: lerpDouble(bar, other.bar, t)!,
      xs: lerpDouble(xs, other.xs, t)!,
      sm: lerpDouble(sm, other.sm, t)!,
      button: lerpDouble(button, other.button, t)!,
      input: lerpDouble(input, other.input, t)!,
      card: lerpDouble(card, other.card, t)!,
      window: lerpDouble(window, other.window, t)!,
      panel: lerpDouble(panel, other.panel, t)!,
      bubble: lerpDouble(bubble, other.bubble, t)!,
      pill: lerpDouble(pill, other.pill, t)!,
      controlRadius: lerpDouble(controlRadius, other.controlRadius, t)!,
      surfaceRadius: lerpDouble(surfaceRadius, other.surfaceRadius, t)!,
      radiusSmall: lerpDouble(radiusSmall, other.radiusSmall, t)!,
      fieldRadius: lerpDouble(fieldRadius, other.fieldRadius, t)!,
      panelRadius: lerpDouble(panelRadius, other.panelRadius, t)!,
      modalRadius: lerpDouble(modalRadius, other.modalRadius, t)!,
      buttonHeight: lerpDouble(buttonHeight, other.buttonHeight, t)!,
      buttonSmallHeight: lerpDouble(
        buttonSmallHeight,
        other.buttonSmallHeight,
        t,
      )!,
      buttonLargeHeight: lerpDouble(
        buttonLargeHeight,
        other.buttonLargeHeight,
        t,
      )!,
      iconButtonSize: lerpDouble(iconButtonSize, other.iconButtonSize, t)!,
      iconButtonSmallSize: lerpDouble(
        iconButtonSmallSize,
        other.iconButtonSmallSize,
        t,
      )!,
      inputHeight: lerpDouble(inputHeight, other.inputHeight, t)!,
      titleBarHeight: lerpDouble(titleBarHeight, other.titleBarHeight, t)!,
      osBarHeight: lerpDouble(osBarHeight, other.osBarHeight, t)!,
      rowHeight: lerpDouble(rowHeight, other.rowHeight, t)!,
      rowTableHeight: lerpDouble(rowTableHeight, other.rowTableHeight, t)!,
      controlPadXSm: lerpDouble(controlPadXSm, other.controlPadXSm, t)!,
      controlPadXMd: lerpDouble(controlPadXMd, other.controlPadXMd, t)!,
      cardPad: lerpDouble(cardPad, other.cardPad, t)!,
      sheetPad: lerpDouble(sheetPad, other.sheetPad, t)!,
      tagPillHeight: lerpDouble(tagPillHeight, other.tagPillHeight, t)!,
      ease: t < 0.5 ? ease : other.ease,
      spring: t < 0.5 ? spring : other.spring,
      fast: Duration(
        microseconds: lerpDouble(
          fast.inMicroseconds,
          other.fast.inMicroseconds,
          t,
        )!.round(),
      ),
      base: Duration(
        microseconds: lerpDouble(
          base.inMicroseconds,
          other.base.inMicroseconds,
          t,
        )!.round(),
      ),
      slow: Duration(
        microseconds: lerpDouble(
          slow.inMicroseconds,
          other.slow.inMicroseconds,
          t,
        )!.round(),
      ),
      quick: Duration(
        microseconds: lerpDouble(
          quick.inMicroseconds,
          other.quick.inMicroseconds,
          t,
        )!.round(),
      ),
      standard: Duration(
        microseconds: lerpDouble(
          standard.inMicroseconds,
          other.standard.inMicroseconds,
          t,
        )!.round(),
      ),
    );
  }

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is UiTokens &&
          other.p2 == p2 &&
          other.p4 == p4 &&
          other.p6 == p6 &&
          other.p8 == p8 &&
          other.p10 == p10 &&
          other.p12 == p12 &&
          other.p14 == p14 &&
          other.p16 == p16 &&
          other.p18 == p18 &&
          other.p20 == p20 &&
          other.p24 == p24 &&
          other.p28 == p28 &&
          other.p32 == p32 &&
          other.p40 == p40 &&
          other.p48 == p48 &&
          other.p56 == p56 &&
          other.spaceSmall == spaceSmall &&
          other.spaceMedium == spaceMedium &&
          other.spaceLarge == spaceLarge &&
          other.bar == bar &&
          other.xs == xs &&
          other.sm == sm &&
          other.button == button &&
          other.input == input &&
          other.card == card &&
          other.window == window &&
          other.panel == panel &&
          other.bubble == bubble &&
          other.pill == pill &&
          other.controlRadius == controlRadius &&
          other.surfaceRadius == surfaceRadius &&
          other.radiusSmall == radiusSmall &&
          other.fieldRadius == fieldRadius &&
          other.panelRadius == panelRadius &&
          other.modalRadius == modalRadius &&
          other.buttonHeight == buttonHeight &&
          other.buttonSmallHeight == buttonSmallHeight &&
          other.buttonLargeHeight == buttonLargeHeight &&
          other.iconButtonSize == iconButtonSize &&
          other.iconButtonSmallSize == iconButtonSmallSize &&
          other.inputHeight == inputHeight &&
          other.titleBarHeight == titleBarHeight &&
          other.osBarHeight == osBarHeight &&
          other.rowHeight == rowHeight &&
          other.rowTableHeight == rowTableHeight &&
          other.controlPadXSm == controlPadXSm &&
          other.controlPadXMd == controlPadXMd &&
          other.cardPad == cardPad &&
          other.sheetPad == sheetPad &&
          other.tagPillHeight == tagPillHeight &&
          other.ease == ease &&
          other.spring == spring &&
          other.fast == fast &&
          other.base == base &&
          other.slow == slow &&
          other.quick == quick &&
          other.standard == standard &&
          other.spinner == spinner &&
          other.pulse == pulse &&
          other.skeleton == skeleton &&
          other.typing == typing &&
          other.hintDelay == hintDelay;

  @override
  int get hashCode => Object.hashAll([
    p2,
    p4,
    p6,
    p8,
    p10,
    p12,
    p14,
    p16,
    p18,
    p20,
    p24,
    p28,
    p32,
    p40,
    p48,
    p56,
    spaceSmall,
    spaceMedium,
    spaceLarge,
    bar,
    xs,
    sm,
    button,
    input,
    card,
    window,
    panel,
    bubble,
    pill,
    controlRadius,
    surfaceRadius,
    radiusSmall,
    fieldRadius,
    panelRadius,
    modalRadius,
    buttonHeight,
    buttonSmallHeight,
    buttonLargeHeight,
    iconButtonSize,
    iconButtonSmallSize,
    inputHeight,
    titleBarHeight,
    osBarHeight,
    rowHeight,
    rowTableHeight,
    controlPadXSm,
    controlPadXMd,
    cardPad,
    sheetPad,
    tagPillHeight,
    ease,
    spring,
    fast,
    base,
    slow,
    quick,
    standard,
    spinner,
    pulse,
    skeleton,
    typing,
    hintDelay,
  ]);
}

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

/// The radius scale as constants, for `const` decorations. The same values as [UiTokens].
abstract final class UiRadius {
  static const xs = 6.0;
  static const sm = 8.0;
  static const button = 10.0;
  static const input = 12.0;
  static const card = 14.0;
  static const panel = 20.0;
  static const bubble = 18.0;
  static const pill = 999.0;
}

/// Motion as constants, for `const` animations. The same values as [UiTokens].
abstract final class UiMotionTokens {
  static const ease = Cubic(0.2, 0.8, 0.2, 1);
  static const spring = Cubic(0.16, 1.0, 0.3, 1.0);
  static const fast = Duration(milliseconds: 120);
  static const base = Duration(milliseconds: 200);
  static const slow = Duration(milliseconds: 340);
}
