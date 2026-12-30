import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/figcraft_tokens.g.dart' as fc;

enum IcDensityMode {
  compact,
  comfortable,
  spacious;

  static IcDensityMode parse(String? raw) =>
      switch (raw?.trim().toLowerCase()) {
        'compact' => IcDensityMode.compact,
        'spacious' => IcDensityMode.spacious,
        _ => IcDensityMode.comfortable,
      };
}

@immutable
final class IcDensityTokens {
  const IcDensityTokens({
    required this.controlHeightSm,
    required this.controlHeightMd,
    required this.controlHeightLg,
    required this.rowHeight,
    required this.cardPad,
    required this.sheetPad,
  });

  final double controlHeightSm;
  final double controlHeightMd;
  final double controlHeightLg;
  final double rowHeight;
  final double cardPad;
  final double sheetPad;

  static const compact = IcDensityTokens(
    controlHeightSm: fc.IcDensity.controlHeightSm,
    controlHeightMd: fc.IcDensity.controlHeightMd,
    controlHeightLg: fc.IcDensity.controlHeightLg,
    rowHeight: fc.IcDensity.rowHeight,
    cardPad: fc.IcDensity.cardPad,
    sheetPad: fc.IcDensity.sheetPad,
  );

  static const comfortable = IcDensityTokens(
    controlHeightSm: fc.IcDensityComfortable.controlHeightSm,
    controlHeightMd: fc.IcDensityComfortable.controlHeightMd,
    controlHeightLg: fc.IcDensityComfortable.controlHeightLg,
    rowHeight: fc.IcDensityComfortable.rowHeight,
    cardPad: fc.IcDensityComfortable.cardPad,
    sheetPad: fc.IcDensityComfortable.sheetPad,
  );

  static const spacious = IcDensityTokens(
    controlHeightSm: fc.IcDensitySpacious.controlHeightSm,
    controlHeightMd: fc.IcDensitySpacious.controlHeightMd,
    controlHeightLg: fc.IcDensitySpacious.controlHeightLg,
    rowHeight: fc.IcDensitySpacious.rowHeight,
    cardPad: fc.IcDensitySpacious.cardPad,
    sheetPad: fc.IcDensitySpacious.sheetPad,
  );

  static IcDensityTokens forMode(IcDensityMode mode) => switch (mode) {
    IcDensityMode.compact => compact,
    IcDensityMode.comfortable => comfortable,
    IcDensityMode.spacious => spacious,
  };
}

@immutable
final class IcSpacing {
  const IcSpacing({
    this.p2 = fc.IcFoundation.space2,
    this.p4 = fc.IcFoundation.space4,
    this.p6 = fc.IcFoundation.space6,
    this.p8 = fc.IcFoundation.space8,
    this.p10 = fc.IcFoundation.space10,
    this.p12 = fc.IcFoundation.space12,
    this.p14 = fc.IcFoundation.space14,
    this.p16 = fc.IcFoundation.space16,
    this.p20 = fc.IcFoundation.space20,
    this.p24 = fc.IcFoundation.space24,
    this.p32 = fc.IcFoundation.space32,
    this.controlSm = fc.IcDensityComfortable.controlHeightSm,
    this.controlMd = fc.IcDensityComfortable.controlHeightMd,
    this.controlLg = fc.IcDensityComfortable.controlHeightLg,
  });

  final double p2;
  final double p4;
  final double p6;
  final double p8;
  final double p10;
  final double p12;
  final double p14;
  final double p16;
  final double p20;
  final double p24;
  final double p32;
  final double controlSm;
  final double controlMd;
  final double controlLg;

  static const standard = IcSpacing();

  factory IcSpacing.forDensity(IcDensityMode mode) {
    final d = IcDensityTokens.forMode(mode);
    return IcSpacing(
      controlSm: d.controlHeightSm,
      controlMd: d.controlHeightMd,
      controlLg: d.controlHeightLg,
    );
  }
}

@immutable
final class IcRadii {
  const IcRadii({
    this.bar = fc.IcFoundation.radiusBar,
    this.sm = fc.IcFoundation.radiusXs,
    this.md = fc.IcFoundation.radiusSm,
    this.keyCap = fc.IcFoundation.radiusXs,
    this.input = fc.IcFoundation.radiusInput,
    this.button = fc.IcFoundation.radiusButton,
    this.card = fc.IcFoundation.radiusCard,
    this.cardV81 = fc.IcFoundation.radiusCardV81,
    this.controlV81 = fc.IcFoundation.radiusControlV81,
    this.window = fc.IcFoundation.radiusWindow,
    this.bubble = fc.IcFoundation.radiusBubble,
    this.panel = fc.IcFoundation.radiusPanel,
    this.shellWindow = fc.IcFoundation.radiusShellWindow,
    this.shellPane = fc.IcFoundation.radiusShellPane,
    this.pill = fc.IcFoundation.radiusPill,
    this.cornerSmoothing = fc.IcFoundation.cornerSmoothing,
  });

  final double bar;
  final double sm;
  final double md;
  final double keyCap;
  final double input;
  final double button;
  final double card;
  final double cardV81;
  final double controlV81;
  final double window;
  final double bubble;
  final double panel;
  final double shellWindow;
  final double shellPane;
  final double pill;
  final double cornerSmoothing;

  static const standard = IcRadii();
}

@immutable
final class IcBlur {
  const IcBlur({
    this.bar = fc.IcFoundation.blurBar,
    this.pill = fc.IcFoundation.blurPill,
    this.shell = fc.IcFoundation.blurShell,
    this.chrome = fc.IcFoundation.blurChrome,
  });

  final double bar;
  final double pill;
  final double shell;
  final double chrome;

  static const standard = IcBlur();
}

abstract final class IcSquircle {
  static ShapeBorder border(
    double radius, {
    BorderSide side = BorderSide.none,
  }) => ContinuousRectangleBorder(
    borderRadius: BorderRadius.circular(radius * 1.45),
    side: side,
  );
}

@immutable
final class IcElevation {
  const IcElevation({
    this.flat = const [],
    this.md = const [
      BoxShadow(
        color: fc.IcFoundation.shadowInkLightMd,
        offset: Offset(0, 4),
        blurRadius: 12,
      ),
    ],
    this.xl = const [
      BoxShadow(
        color: fc.IcFoundation.shadowInkLightXl,
        offset: Offset(0, 12),
        blurRadius: 28,
        spreadRadius: -4,
      ),
    ],
  });

  final List<BoxShadow> flat;
  final List<BoxShadow> md;
  final List<BoxShadow> xl;

  static const standard = IcElevation();
  static const dark = IcElevation(
    md: [
      BoxShadow(
        color: fc.IcFoundation.shadowInkDarkMd,
        offset: Offset(0, 4),
        blurRadius: 12,
      ),
    ],
    xl: [
      BoxShadow(
        color: fc.IcFoundation.shadowInkDarkXl,
        offset: Offset(0, 12),
        blurRadius: 28,
        spreadRadius: -4,
      ),
    ],
  );

  static IcElevation forBrightness(Brightness brightness) =>
      brightness == Brightness.dark ? dark : standard;
}

abstract final class IcFocusRing {
  static List<BoxShadow> forColors({
    required Color inner,
    required Color outer,
  }) => [
    BoxShadow(color: inner, spreadRadius: 1),
    BoxShadow(color: outer, spreadRadius: 3),
  ];
}

@immutable
final class IcMotion {
  const IcMotion({
    this.micro = const Duration(milliseconds: 100),
    this.control = const Duration(milliseconds: 160),
    this.expander = const Duration(milliseconds: 220),
    this.popoverIn = const Duration(milliseconds: 180),
    this.popoverOut = const Duration(milliseconds: 120),
    this.sheet = const Duration(milliseconds: 240),
    this.window = const Duration(milliseconds: 260),
    this.reducedDuration = const Duration(milliseconds: 120),
    this.pulse = const Duration(milliseconds: 1400),
    this.microCurve = const Cubic(0.2, 0.0, 0.0, 1.0),
    this.expanderCurve = const Cubic(0.22, 1.0, 0.36, 1.0),
    this.windowCurve = Curves.easeOutCubic,
    this.isReduced = false,
  });

  final Duration micro;
  final Duration control;
  final Duration expander;
  final Duration popoverIn;
  final Duration popoverOut;
  final Duration sheet;
  final Duration window;
  final Duration reducedDuration;
  final Duration pulse;
  final Curve microCurve;
  final Curve expanderCurve;
  final Curve windowCurve;
  final bool isReduced;

  Duration get panel => expander;
  Curve get easeOut => isReduced ? Curves.linear : microCurve;

  static const standard = IcMotion();
  static const reduced = IcMotion(
    micro: Duration(milliseconds: 120),
    control: Duration(milliseconds: 120),
    expander: Duration(milliseconds: 120),
    popoverIn: Duration(milliseconds: 120),
    popoverOut: Duration(milliseconds: 120),
    sheet: Duration(milliseconds: 120),
    window: Duration(milliseconds: 120),
    pulse: Duration.zero,
    microCurve: Curves.linear,
    expanderCurve: Curves.linear,
    windowCurve: Curves.linear,
    isReduced: true,
  );
}
